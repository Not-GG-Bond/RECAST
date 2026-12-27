'use strict';

// This executes the production ExtendScript text against a small in-memory DOM.
// It verifies order and state contracts only. It neither connects to Photoshop
// nor establishes whether a particular Photoshop build repaints its crop grid.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const sourceText = fs.readFileSync(path.join(__dirname, '../host/FillCapture.cs'), 'utf8');

function captureScript() {
  const methodAt = sourceText.indexOf('static Dictionary<string,object> CaptureCanvas(');
  assert(methodAt >= 0, 'production CaptureCanvas method exists');
  const marker = 'string script=@"';
  const start = sourceText.indexOf(marker, methodAt);
  assert(start >= 0, 'production CaptureCanvas script exists');
  let script = '';
  for (let at = start + marker.length; at < sourceText.length; at++) {
    if (sourceText[at] !== '"') { script += sourceText[at]; continue; }
    if (sourceText[at + 1] === '"') { script += '"'; at++; continue; }
    return script;
  }
  throw new Error('production C# verbatim script is unterminated');
}

const productionScript = captureScript();
assert.match(sourceText, /CaptureCanvas\(folder,expand,false,false\)/, 'ordinary Capture disables the generation-only gate');
assert.match(sourceText, /CaptureCanvas\(folder,mode=="expand",mode=="auto"\s*\|\|\s*mode=="material",true,mode=="material"\)/, 'CaptureForGeneration enables the generation-only gate');
let passes = 0;
function check(value, name) { assert.ok(value, name); passes++; console.log('PASS: ' + name); }

function run(options = {}) {
  const events = [], flags = { release: true, selected: true, tool: 'cropTool', ...options };
  let tool = flags.tool, toolReads = 0, duplicateCalls = 0;
  const px = value => ({ as: unit => { assert.equal(unit, 'px'); return value; } });
  const rect = values => values.map(px);
  const channel = name => ({ name, kind: 'component', remove() { throw new Error('unexpected component deletion'); } });
  const channels = [channel('R'), channel('G'), channel('B')];
  channels.add = () => { const alpha = { name: '', kind: 'alpha' }; channels.push(alpha); return alpha; };
  channels.getByName = name => { const result = channels.find(channel => channel.name === name); assert.ok(result); return result; };
  let active;
  const copy = {
    activeLayer: { bounds: rect(flags.ink || [0,0,160,100]) },
    width: px(160), height: px(100), mode: 'RGB', channels, componentChannels: channels.slice(),
    selection: {
      get bounds() { events.push('copy:selection'); return rect([16, 12, 144, 88]); },
      deselect() { events.push('copy:deselect'); }, invert() { events.push('copy:invert'); },
      selectAll() { events.push('copy:selectAll'); }, store() { events.push('copy:store'); }
    },
    crop() { events.push('copy:crop'); }, convertProfile() { events.push('copy:profile'); },
    saveAs(file) { events.push('copy:save:' + file.name); },
    close() { events.push('copy:close'); }
  };
  const source = {
    id: 41, name: 'Offline crop fixture', width: px(160), height: px(100), activeLayer: { id: 9 },
    selection: {
      get bounds() { events.push('source:selection'); if (!flags.selected) throw new Error('no selection'); return rect([20, 20, 140, 80]); },
      store() { events.push('source:store'); }
    },
    duplicate() {
      duplicateCalls++; events.push('source:duplicate');
      if (flags.failDuplicate) throw new Error('OFFLINE_DUPLICATE_SENTINEL');
      active = copy; return copy;
    }
  };
  if (flags.layer) {
    source.layers = [{id: 8}, source.activeLayer];
    source.activeLayer.parent = source;
    copy.layers = [{visible:true}, {visible:false}];
  } else source.activeLayer.parent = {typename:'LayerSet',id:7,parent:{typename:'LayerSet',id:31,parent:source}};
  active = source;
  const app = {
    documents: { length: flags.noDocuments ? 0 : 1 },
    preferences: { rulerUnits: 'initial-units' }, displayDialogs: 'initial-dialogs',
    get activeDocument() { return active; },
    set activeDocument(value) { events.push(value === source ? 'active:source' : 'active:copy'); active = value; },
    get currentTool() { toolReads++; events.push('tool:get'); return tool; },
    set currentTool(value) { events.push('tool:set:' + value); if (flags.failToolChange) throw new Error('OFFLINE_TOOL_SENTINEL'); tool = value; }
  };
  function Reference() {}
  Reference.prototype.putEnumerated = Reference.prototype.putProperty = function () {};
  function Descriptor() {}
  Descriptor.prototype.putReference = function () {};
  const context = {
    app, ActionReference: Reference, ActionDescriptor: Descriptor,
    charIDToTypeID: value => value, stringIDToTypeID: value => value,
    executeActionGet: () => ({ getInteger: () => 123 }), executeAction: () => { events.push('action'); },
    UnitValue: px, File: function (name) { this.name = name; },
    PNGSaveOptions: function () {}, PhotoshopSaveOptions: function () {}, LargeDocumentFormatSaveOptions: function () {},
    Units: { PIXELS: 'pixels' }, DialogModes: { NO: 'no-dialogs' },
    SelectionType: { REPLACE: 'replace' }, DocumentMode: { RGB: 'RGB' }, ChangeMode: { RGB: 'RGB' },
    BitsPerChannelType: { EIGHT: 8 }, ChannelType: { COMPONENT: 'component' },
    Intent: { RELATIVECOLORIMETRIC: 'relative' }, Extension: { LOWERCASE: 'lowercase' },
    SaveOptions: { DONOTSAVECHANGES: 'discard-copy' }
  };
  const replacements = {
    CREATIONKIND: JSON.stringify(flags.studio ? 'studio' : flags.layer ? 'layer' : null), PREVIEWPATH: JSON.stringify('offline-preview.png'), IMAGEPATH: JSON.stringify('offline-image.png'), MASKPATH: JSON.stringify('offline-mask'),
    SELECTIONNAME: JSON.stringify('Offline alpha'), EXPAND: String(!!flags.expand),
    AUTOMATIC: String(!!flags.automatic), RELEASESELECTION: String(!!flags.release), MATERIAL: String(!!flags.material)
  };
  let script = productionScript;
  for (const [token, value] of Object.entries(replacements)) script = script.split(token).join(value);
  let meta, error;
  try { meta = vm.runInNewContext('(function(){' + script + '\n})()', context, { timeout: 1000 }); }
  catch (caught) { error = caught; }
  return { app, source, copy, events, meta, error, tool, toolReads, duplicateCalls, active };
}

function restored(result) {
  return result.active === result.source && result.app.preferences.rulerUnits === 'initial-units' && result.app.displayDialogs === 'initial-dialogs';
}

const generated = run();
const studio = run({studio:true,release:false,automatic:true,selected:true});
check(studio.meta.global && !studio.meta.selection && studio.meta.captureHistoryId===123 && restored(studio) && studio.toolReads===0, 'Studio records history without consuming selection or switching tools');
if (generated.error) throw generated.error;
check(generated.meta.sourceParents==='7/31','capture freezes group and artboard identities');
check(!generated.error && generated.meta.cropToolReleased === true && generated.tool === 'moveTool', 'generation with cropTool leaves moveTool active and returns an explicit tool-release marker in the mocked production script');
check(generated.events.indexOf('tool:set:moveTool') < generated.events.indexOf('source:selection') && generated.events.indexOf('source:selection') < generated.events.indexOf('source:duplicate'), 'crop exit happens before selection inspection and temporary-document creation');
check(generated.events.filter(event => event.startsWith('tool:set:')).join() === 'tool:set:moveTool' && restored(generated), 'capture cleanup restores document/preferences while deliberately preserving the crop exit');

const layer = run({ layer:true, release:false, selected:false, automatic:true });
if (layer.error) throw layer.error;
check(layer.meta.referenceKind === 'layer' && !layer.copy.layers[0].visible && layer.copy.layers[1].visible && restored(layer), 'only layer capture traverses the source and isolates the selected layer on the duplicate');
const expansion = run({ selected: false, expand: true });
check(!expansion.error && expansion.meta.autoExpand === true && expansion.meta.cropToolReleased === true && expansion.tool === 'moveTool', 'generation of an expanded canvas without a selection exits crop before the mocked transparency/mask capture');
const global = run({ selected: false, automatic: true });
check(!global.error && global.meta.global && global.meta.cropToolReleased === true, 'automatic generation of an opaque canvas or interior hole uses the full image');
const strip = run({ selected:false,automatic:true,ink:[25,0,160,100] });
check(!strip.error && strip.meta.autoExpand && !strip.meta.global,'automatic generation detects a transparent strip along the canvas edge');
const material = run({ selected: false, automatic: true, material: true });
check(!material.error && material.meta.global === true && material.meta.cropToolReleased === true, 'material generation shares the generation-only crop exit without altering full-image scope');

const ordinary = run({ release: false });
check(!ordinary.error && ordinary.toolReads === 0 && ordinary.tool === 'cropTool' && !ordinary.meta.cropToolReleased && restored(ordinary), 'ordinary Capture leaves cropTool completely untouched, including its getter');
for (const tool of ['paintbrushTool', 'moveTool', 'perspectiveCropTool']) {
  const result = run({ tool });
  check(!result.error && result.tool === tool && !result.meta.cropToolReleased && !result.events.some(event => event.startsWith('tool:set:')), 'generation preserves the unrelated tool ' + tool + ' without a tool setter');
}

const failedExport = run({ failDuplicate: true });
check(failedExport.error && failedExport.error.message.includes('OFFLINE_DUPLICATE_SENTINEL') && failedExport.tool === 'moveTool' && restored(failedExport), 'later capture failure does not restore cropTool or skip normal document/preference cleanup');
const ordinaryFailure = run({ release: false, failDuplicate: true });
check(ordinaryFailure.error && ordinaryFailure.tool === 'cropTool' && ordinaryFailure.toolReads === 0 && restored(ordinaryFailure), 'failed ordinary capture still preserves the original crop tool');
const toolFailure = run({ failToolChange: true });
check(toolFailure.error && toolFailure.error.message.includes('OFFLINE_TOOL_SENTINEL') && toolFailure.error.message.includes('裁剪') && toolFailure.duplicateCalls === 0 && !toolFailure.events.includes('source:selection') && restored(toolFailure), 'a tool-change failure stops before selection/duplicate work and reports its crop stage');
const noDocument = run({ noDocuments: true });
check(noDocument.error && noDocument.toolReads === 0 && noDocument.duplicateCalls === 0 && !noDocument.events.some(event => event.startsWith('tool:set:')), 'no-document validation runs before any tool inspection or mutation');
console.log('RESULT: ' + passes + ' offline production-script checks passed; real Photoshop crop-grid behavior is not tested here.');
