'use strict';
// The current Photoshop image is separate from stable uploaded-reference labels.
function createReferenceMentions({ input, panel, list, getReferences, referenceAt = () => false, getAnchorRect = () => input.getBoundingClientRect(), presentNative = () => {}, blocked = () => false, onOpenChange = () => {}, getCurrentPreview = async () => null, onCurrentPreview = () => {} }) {
  let opened = false, composing = false, applying = false, active = 0, matches = [], range = null;
  let currentPreview = null, previewSequence = 0, previewLoading = false;
  let nativePopup = false, session = 0, frame = 0;
  const thumbnails = new Map();
  const thumbnailQueue = []; let thumbnailLoads = 0;
  const current = Object.freeze({ source: 'current', mentionId: 'current', name: '点击生成时读取 PS 当前画面' });
  const available = () => [current, ...getReferences()];
  // Chat drafts are cloned on every render.  Mention identity is the stable
  // source + number pair; object identity (or a display filename) is not.
  const sameReference = (a, b) => a === b || (!!a && !!b && a.source === b.source && String(a.mentionId) === String(b.mentionId));
  const availableReference = reference => available().some(item => sameReference(item, reference));
  const label = reference => reference.source === 'current' ? '@当前画面' : `@参考图${reference.mentionId}`;
  function close() {
    range = null; panel.hidden = true; input.setAttribute('aria-expanded', 'false'); input.removeAttribute('aria-activedescendant');
    if (opened) { opened = false; if (nativePopup) presentNative({ open: false, session }); onOpenChange(false); }
  }
  function thumbnail(reference) {
    const source = reference.source === 'current' ? currentPreview?.dataUrl : reference.dataUrl;
    if (!source) return '';
    const saved = thumbnails.get(reference);
    if (saved?.source === source) return saved.data;
    const pending = { source, data: '' }; thumbnails.set(reference, pending);
    thumbnailQueue.push({ reference, pending }); pumpThumbnails(); return '';
  }
  function pumpThumbnails() {
    // Unlimited reference counts must not start dozens of full-image decodes
    // together. These small previews never replace the generation originals.
    while (thumbnailLoads < 2 && thumbnailQueue.length) {
      const { reference, pending } = thumbnailQueue.shift();
      if (thumbnails.get(reference) !== pending) continue;
      thumbnailLoads++;
      const image = new Image();
      const finish = () => { image.onload = image.onerror = null; image.src = ''; thumbnailLoads--; schedulePosition(); pumpThumbnails(); };
      image.onload = () => {
        if (thumbnails.get(reference) === pending) {
          const canvas = document.createElement('canvas'), scale = Math.min(1, 80 / Math.max(image.naturalWidth, image.naturalHeight));
          canvas.width = Math.max(1, Math.round(image.naturalWidth * scale)); canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
          try { canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height); pending.data = canvas.toDataURL('image/png'); }
          catch { pending.data = ''; } finally { canvas.width = 0; }
        }
        finish();
      };
      image.onerror = finish; image.src = pending.source;
    }
  }
  function position() {
    if (!opened || !range) return;
    const anchor = getAnchorRect(range.start);
    if (!anchor) { close(); return; }
    if (nativePopup) {
      presentNative({ open: true, session, anchor: { x: anchor.x ?? anchor.left, y: anchor.y ?? anchor.top, width: anchor.width, height: anchor.height }, viewport: { width: window.innerWidth, height: window.innerHeight }, active,
        items: matches.map(reference => ({ mentionId: reference.mentionId, label: label(reference), name: reference.name, thumbnail: thumbnail(reference) })) });
      return;
    }
    // Browser-only fallback follows the trigger too; the real plugin uses an
    // owned popup so it can extend above the HWND without resizing the toolbar.
    const width = Math.min(320, window.innerWidth - 16);
    panel.style.position = 'fixed'; panel.style.width = `${width}px`; panel.style.bottom = 'auto'; panel.style.right = 'auto';
    panel.style.left = `${Math.max(8, Math.min((anchor.x ?? anchor.left) - 10, window.innerWidth - width - 8))}px`;
    panel.style.maxHeight = `${Math.max(50, window.innerHeight - 16)}px`;
    const height = panel.getBoundingClientRect().height, above = (anchor.y ?? anchor.top) - height - 6;
    panel.style.top = `${Math.max(8, Math.min(above >= 8 ? above : (anchor.y ?? anchor.top) + anchor.height + 6, window.innerHeight - height - 8))}px`;
  }
  function schedulePosition() {
    if (!opened || frame) return;
    frame = requestAnimationFrame(() => { frame = 0; position(); });
  }
  function imageFor(reference) {
    const dataUrl = reference.source === 'current' ? currentPreview?.dataUrl : reference.dataUrl;
    const image = document.createElement(dataUrl ? 'img' : 'span');
    if (dataUrl) { image.src = dataUrl; image.alt = ''; if (reference.source === 'current') image.className = 'current-image-thumbnail'; }
    else { image.className = 'current-image-icon'; image.textContent = previewLoading ? '…' : 'PS'; image.setAttribute('aria-hidden', 'true'); }
    return image;
  }
  async function loadCurrentPreview() {
    const sequence = ++previewSequence;
    previewLoading = true;
    try { const preview = await getCurrentPreview(); if (sequence !== previewSequence) return; currentPreview = preview?.dataUrl ? preview : null; }
    catch { if (sequence !== previewSequence) return; currentPreview = null; }
    if (sequence !== previewSequence) return;
    previewLoading = false; onCurrentPreview(currentPreview);
    // Do not rebuild the options: it resets keyboard highlight and caret range.
    const option = opened && list.querySelector('#reference-option-current');
    if (option) option.firstChild.replaceWith(imageFor(current));
    schedulePosition();
  }
  function choose(reference) {
    if (!range || (range.original!==undefined && input.value!==range.original) || blocked() || !availableReference(reference)) { close(); return; }
    const after = input.value.slice(range.end);
    const inserted = label(reference) + (range.original!==undefined || /^\s/.test(after) ? '' : ' ');
    input.setRangeText(inserted, range.start, range.end, 'end'); close(); input.focus();
    applying = true;
    try { input.dispatchEvent(new Event('input', { bubbles: true })); } finally { applying = false; }
  }
  function highlight() {
    Array.from(list.children).forEach((node, index) => {
      const selected = index === active && matches.length > 0;
      node.setAttribute('aria-selected', String(selected)); node.classList.toggle('active', selected);
    });
    if (matches.length) input.setAttribute('aria-activedescendant', `reference-option-${matches[active].mentionId}`);
    else input.removeAttribute('aria-activedescendant');
    // scrollIntoView also scrolls the editor's ancestors and the whole WebView.
    // Keep keyboard navigation confined to this list.
    const row = matches.length && list.children[active];
    if (row) {
      if (row.offsetTop < list.scrollTop) list.scrollTop = row.offsetTop;
      else if (row.offsetTop + row.offsetHeight > list.scrollTop + list.clientHeight) list.scrollTop = row.offsetTop + row.offsetHeight - list.clientHeight;
    }
    if (opened) position();
  }
  function refresh() {
    if (applying) return;
    if (composing || blocked() || input.selectionStart !== input.selectionEnd) { close(); return; }
    const end = input.selectionStart, found = input.value.slice(0, end).match(/[@＠]([^@＠\s]*)$/u);
    if (!found) { close(); return; }
    const query = found[1].toLocaleLowerCase(); range = { start: end - found[0].length, end };
    if (referenceAt(range.start)) { close(); return; }
    showMatches(query);
  }
  function replaceMissing(start,end) {
    if (blocked() || composing || start<0 || end<=start || end>input.value.length) return;
    close(); input.focus(); input.setSelectionRange(end,end);
    range={start,end,original:input.value}; showMatches('');
  }
  function showMatches(query) {
    matches = available().filter(reference => `${label(reference)} ${reference.name}`.toLocaleLowerCase().includes(query)); active = 0;
    if (!opened) { previewLoading = true; }
    const availableReferences = new Set(available());
    for (const reference of thumbnails.keys()) if (!availableReferences.has(reference)) thumbnails.delete(reference);
    list.replaceChildren();
    for (const reference of matches) {
      const option = document.createElement('button'); option.type = 'button'; option.className = 'reference-option';
      option.id = `reference-option-${reference.mentionId}`; option.setAttribute('role', 'option'); option.tabIndex = -1;
      const image = imageFor(reference);
      const info = document.createElement('span'), title = document.createElement('strong'), detail = document.createElement('small');
      title.textContent = label(reference); detail.textContent = reference.name; info.append(title, detail);
      option.append(image, info); option.onclick = () => choose(reference); list.appendChild(option);
    }
    if (!matches.length) { const empty = document.createElement('p'); empty.className = 'mention-empty'; empty.textContent = '没有匹配的参考图'; list.appendChild(empty); }
    panel.hidden = nativePopup; input.setAttribute('aria-expanded', 'true');
    const first = !opened;
    if (first) { opened = true; session++; onOpenChange(true); }
    highlight();
    if (first) loadCurrentPreview();
  }
  input.setAttribute('aria-autocomplete', 'list'); input.setAttribute('aria-controls', list.id); input.setAttribute('aria-expanded', 'false');
  input.addEventListener('input', refresh); input.addEventListener('click', refresh);
  input.addEventListener('blur', close);
  input.addEventListener('scroll', schedulePosition);
  window.addEventListener?.('resize', schedulePosition);
  document.addEventListener('selectionchange', () => {
    if (!opened || composing) return;
    if (document.activeElement !== input || input.selectionStart !== input.selectionEnd) { close(); return; }
    // Rendering a reference thumbnail emits selectionchange too. A stable
    // selection only needs a position update, never a close/open or read of PS.
    if (range && input.selectionStart === range.end) schedulePosition(); else refresh();
  });
  document.addEventListener('pointerdown', event => { if (!input.contains?.(event.target) && !panel.contains?.(event.target)) close(); });
  input.addEventListener('compositionstart', () => { composing = true; close(); });
  input.addEventListener('compositionend', () => { composing = false; refresh(); });
  input.addEventListener('keydown', event => {
    if (!opened || composing || event.isComposing || event.keyCode === 229 || event.ctrlKey || event.metaKey || event.altKey) return;
    if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); close(); }
    else if (matches.length && ['ArrowDown', 'ArrowUp', 'Enter'].includes(event.key)) {
      event.preventDefault(); event.stopPropagation();
      if (event.key === 'Enter') choose(matches[active]);
      else { active = (active + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length; highlight(); }
    }
  });
  input.addEventListener('keyup', event => { if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) refresh(); });
  list.addEventListener('pointerdown', event => event.preventDefault());
  function insert(reference) {
    if (blocked() || !availableReference(reference)) return;
    range = { start: input.selectionStart, end: input.selectionEnd }; choose(reference);
  }
  return { close, refresh, insert, replaceMissing,
    setNative(enabled) { nativePopup = enabled === true; if (opened) { panel.hidden = nativePopup; position(); } },
    pick(sessionId, mentionId) { if (opened && sessionId === session) { const reference = matches.find(r => String(r.mentionId) === String(mentionId)); if (reference) choose(reference); } },
    dismiss(sessionId) { if (sessionId === session) close(); },
    highlightNative(sessionId, mentionId) { if (opened && sessionId === session) { const index = matches.findIndex(r => String(r.mentionId) === String(mentionId)); if (index >= 0 && index !== active) { active = index; highlight(); } } }
  };
}
