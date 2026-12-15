'use strict';
// EXPERIMENT ONLY. Not loaded by any production page or panel.
// Invocation requires a future authorized, dedicated A/B test workspace.
// A normal .psjs launcher may itself be modal; it cannot establish concurrency.
function targetFor(documentId, layerId) {
  if (!Number.isSafeInteger(documentId) || documentId <= 0 || !Number.isSafeInteger(layerId) || layerId <= 0) throw Error('Invalid explicit target');
  return [{ _ref: 'layer', _id: layerId }, { _ref: 'document', _id: documentId }];
}
function descriptorFor(spec, step) {
  if (!Array.isArray(step.expectedRgb) || step.expectedRgb.length !== 3 || !step.expectedRgb.every(v => Number.isInteger(v) && v >= 0 && v <= 255)) throw Error('Explicit expected fixture center RGB required');
  const descriptor = { _target: targetFor(spec.documentId, spec.layerId), _options: { dialogOptions: 'dontDisplay' } };
  if (step.kind === 'comp') {
    if (!Number.isSafeInteger(step.compId) || step.compId <= 0) throw Error('Invalid comp identity');
    return { ...descriptor, _obj: 'setPlacedLayerComp', compID: step.compId };
  }
  if (step.kind === 'replace') {
    // Must be an explicit UXP session token, obtained for the dedicated fixture.
    if (typeof step.sessionToken !== 'string' || !step.sessionToken) throw Error('Missing fixture file token');
    if (!Number.isSafeInteger(step.expectedCompId) || step.expectedCompId <= 0) throw Error('Expected replacement comp identity required');
    return { ...descriptor, _obj: 'placedLayerReplaceContents', null: { _path: step.sessionToken, _kind: 'local' } };
  }
  throw Error('Unsupported probe command');
}
function assertFixtures(ps, spec) {
  const docs = Array.from(ps.app.documents);
  if (docs.length !== 2 || spec.documentId === spec.workingDocumentId) throw Error('Exactly two dedicated fixtures required');
  const a = docs.find(d => d.id === spec.documentId), b = docs.find(d => d.id === spec.workingDocumentId);
  if (!a || !b || a.name !== 'AI Fill nonactive smart TEST A' || b.name !== 'AI Fill nonactive smart TEST B') throw Error('Refusing non-test documents');
  if (ps.app.activeDocument.id !== b.id) throw Error('Working B must already be active');
  if (a.width > 512 || a.height > 512 || b.width > 512 || b.height > 512) throw Error('Dedicated small fixtures only');
  const layer = Array.from(a.layers).find(l => l.id === spec.layerId);
  if (!layer || layer.kind !== 'smartObject') throw Error('A must contain the prepared smart object');
  return { a, b };
}
async function pixels(ps, id) {
  const result = await ps.imaging.getPixels({ documentID: id, colorSpace: 'RGB', componentSize: 8, applyAlpha: false });
  try {
    return { width: result.imageData.width, height: result.imageData.height, components: result.imageData.components,
      bytes: new Uint8Array(await result.imageData.getData()) };
  } finally { result.imageData.dispose(); }
}
function samePixels(a, b) {
  return a.width === b.width && a.height === b.height && a.components === b.components && a.bytes.length === b.bytes.length && a.bytes.every((v, i) => v === b.bytes[i]);
}
async function layerState(ps, spec) {
  const result = await ps.action.batchPlay([{ _obj: 'get', _target: targetFor(spec.documentId, spec.layerId), _options: { dialogOptions: 'dontDisplay' } }], {});
  const descriptor = result[0];
  if (!descriptor || descriptor._obj === 'error' || descriptor.layerID !== spec.layerId || !descriptor.smartObjectMore) throw Error('Explicit layer read did not identify A smart object');
  const more = descriptor.smartObjectMore;
  if (!Array.isArray(more.transform) || more.transform.length !== 8 || !more.transform.every(Number.isFinite)) throw Error('Missing complete smart-object transform');
  if (!more.size || !Number.isFinite(more.size.width) || more.size.width <= 0 ||
      !Number.isFinite(more.size.height) || more.size.height <= 0) throw Error('Missing smart-object dimensions');
  const comps = more.compInfo && more.compInfo.compList;
  if (!Array.isArray(comps) || comps.length < 2) throw Error('Dedicated fixture must expose at least two existing comps');
  let mask = null;
  if (descriptor.hasUserMask) {
    const read = await ps.imaging.getLayerMask({ documentID: spec.documentId, layerID: spec.layerId, kind: 'user', componentSize: 8 });
    try { mask = { width: read.imageData.width, height: read.imageData.height, components: read.imageData.components,
      bounds: JSON.stringify(read.sourceBounds), bytes: new Uint8Array(await read.imageData.getData()) }; }
    finally { read.imageData.dispose(); }
  }
  return { comp: more.comp, transform: JSON.parse(JSON.stringify(more.transform)),
    identity: descriptor.layerID,
    protectedProperties: JSON.stringify({ name: descriptor.name, opacity: descriptor.opacity, visible: descriptor.visible,
      mode: descriptor.mode, bounds: descriptor.bounds, hasUserMask: descriptor.hasUserMask,
      userMaskEnabled: descriptor.userMaskEnabled, userMaskDensity: descriptor.userMaskDensity,
      userMaskFeather: descriptor.userMaskFeather, vectorMask: descriptor.vectorMask }),
    comps: comps.map(c => ({ id: c.ID, name: c.name })), mask,
    width: descriptor.smartObjectMore.size && descriptor.smartObjectMore.size.width,
    height: descriptor.smartObjectMore.size && descriptor.smartObjectMore.size.height };
}
async function runProbe(ps, spec) {
  assertFixtures(ps, spec);
  if (!Array.isArray(spec.steps) || !spec.steps.length || spec.steps.length > 2) throw Error('One comp and optional one replace probe only');
  // Validate every command before the first state-changing call.
  const commands = spec.steps.map(step => descriptorFor(spec, step));
  const events = [], record = (stage, extra = {}) => events.push({ stage, at: Date.now(), activeDocumentId: ps.app.activeDocument.id, ...extra });
  const notifications = [];
  const listener = (event, descriptor) => notifications.push({ event, at: Date.now(), activeDocumentId: ps.app.activeDocument.id,
    documentID: descriptor && descriptor.documentID });
  let listening = false;
  const result = { commandChecksPassed: false, concurrencyProven: false, productionEnabled: false, events, notifications };
  try {
    await ps.action.addNotificationListener(['all'], listener); listening = true;
    const beforeB = await pixels(ps, spec.workingDocumentId), beforeBLayerIds = Array.from(ps.app.documents.find(d => d.id === spec.workingDocumentId).layers).map(l => l.id);
    const { mask: initialMask, ...initialState } = await layerState(ps, spec);
    record('ready', { a: spec.documentId, b: spec.workingDocumentId, layer: spec.layerId,
      before: initialState, hasUserMask: initialMask !== null });
    for (let i = 0; i < commands.length; i++) {
      assertFixtures(ps, spec);
      const step = spec.steps[i], notifyStart = notifications.length;
      const beforeA = await pixels(ps, spec.documentId);
      const beforeLayer = await layerState(ps, spec);
      record('before-command', { kind: step.kind });
      let commandError = null;
      try {
        await ps.core.executeAsModal(async context => {
          if (context.isCancelled) throw Error('Probe cancelled');
          // The event name is production-derived. Whether it HONORS _target
          // for nonactive documents is deliberately an unproved hypothesis.
          const response = await ps.action.batchPlay([commands[i]], {});
          if (!response[0] || response[0]._obj === 'error') throw Error(response[0] && response[0].message || 'Missing action response');
        }, { commandName: 'AI Fill isolated document-target probe', interactive: true, timeOut: 1 });
      } catch (error) { commandError = String(error); }
      record('after-command', { kind: step.kind, error: commandError });
      const b = ps.app.documents.find(d => d.id === spec.workingDocumentId);
      const bUnchanged = samePixels(beforeB, await pixels(ps, spec.workingDocumentId)) &&
        JSON.stringify(Array.from(b.layers).map(l => l.id)) === JSON.stringify(beforeBLayerIds);
      const stayedOnB = ps.app.activeDocument.id === b.id && notifications.slice(notifyStart).every(e => e.activeDocumentId === b.id);
      const aState = await layerState(ps, spec);
      const afterA = await pixels(ps, spec.documentId), aChanged = !samePixels(beforeA, afterA);
      const center = ((Math.floor(afterA.height / 2) * afterA.width) + Math.floor(afterA.width / 2)) * afterA.components;
      const expectedPixels = step.expectedRgb.every((v, c) => Math.abs(afterA.bytes[center + c] - v) <= 1);
      const identityVerified = step.kind === 'comp' ? aState.comp === step.compId :
        Number.isSafeInteger(step.expectedCompId) && aState.comp === step.expectedCompId;
      const geometryPreserved = aState.identity === beforeLayer.identity &&
        JSON.stringify(aState.transform) === JSON.stringify(beforeLayer.transform) &&
        JSON.stringify([aState.width, aState.height]) === JSON.stringify([beforeLayer.width, beforeLayer.height]) &&
        aState.protectedProperties === beforeLayer.protectedProperties;
      const compsPreserved = beforeLayer.comps.every(c => aState.comps.some(next => next.id === c.id && next.name === c.name));
      const maskPreserved = beforeLayer.mask === null ? aState.mask === null : aState.mask !== null &&
        beforeLayer.mask.bounds === aState.mask.bounds && samePixels(beforeLayer.mask, aState.mask);
      // Store mask bytes only in the comparison, not in the event JSON.
      const { mask, ...visibleState } = aState;
      record('verified-command', { kind: step.kind, bUnchanged, stayedOnB, identityVerified, aChanged, expectedPixels,
        geometryPreserved, compsPreserved, maskPreserved, aState: visibleState });
      if (commandError || !bUnchanged || !stayedOnB || !identityVerified || !aChanged || !expectedPixels ||
          !geometryPreserved || !compsPreserved || !maskPreserved) throw Error('Probe failed; no retry, activation fallback or automatic restore');
    }
    result.commandChecksPassed = true; // Never product/visual/concurrency acceptance.
  } catch (error) { result.error = String(error); }
  finally {
    if (listening) try { await ps.action.removeNotificationListener(['all'], listener); }
    catch (error) { result.cleanupError = String(error); result.commandChecksPassed = false; }
  }
  return result;
}
if (typeof module !== 'undefined') module.exports = { targetFor, descriptorFor, runProbe };
