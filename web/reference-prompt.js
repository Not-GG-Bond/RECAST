 'use strict';
// Keep in sync with ReferenceInput.ValidateMentions. Explicit labels work
// mid-sentence. For short 图N, distinguish verbs from compounds like 主图2.
function referenceTokens(extra = '', capturePrefix = false) {
  // Digits are intentionally allowed before a natural 图N token so adjacent
  // labels such as 图1图2 remain two references. Chinese/Latin word
  // compounds like 主图2 remain excluded by the letter/underscore guard.
  const prefix = /(?:[@＠](?:参考)?图|参考图|(?<![\p{L}_])图|(?<=[用按以照看仿像与和或将把从到如同取据对让比给为选跟在是及换成参依、])图)/.source;
  return new RegExp((extra ? extra + '|' : '') + (capturePrefix ? '(' + prefix + ')' : prefix) + '([0-9]+)', 'gu');
}

// Keep the text contract used by generation/drafts while displaying atomic image
// references inside the editable prompt. Data URLs never become prompt text.
function createReferencePrompt(textarea, getReferences, { removedLabel = '（参考图已移除）' } = {}) {
  const input = document.createElement('div');
  for (const attribute of textarea.attributes) if (!['rows', 'placeholder'].includes(attribute.name)) input.setAttribute(attribute.name, attribute.value);
  input.classList.add('reference-prompt'); input.contentEditable = 'true'; input.setAttribute('role', 'textbox'); input.setAttribute('aria-multiline', 'true');
  input.spellcheck = false; input.dataset.placeholder = textarea.placeholder;
  let cached = [0, 0], composing = false, history = [], historyAt = -1, lastTyping = 0, pendingRefresh = false;
  let currentReference = null;
  const focus = input.focus.bind(input);
  const token = node => node.nodeType === 1 && node.classList.contains('prompt-reference');
  function text(node) {
    if (node === input && node.childNodes.length === 1 && node.firstChild.nodeName === 'BR') return '';
    if (node.nodeType === 3) return node.data.replace(/\u00a0/g, ' ');
    if (token(node)) return node.dataset.label || (node.dataset.source === 'current' ? '@当前画面' : '@参考图' + node.dataset.referenceId);
    // Chromium keeps a final BR as a caret placeholder after deleting text
    // next to a noneditable chip. It is not part of the user's prompt.
    if (node.nodeName === 'BR') return node.parentNode === input && node === input.lastChild ? '' : '\n';
    return Array.from(node.childNodes).map(text).join('');
  }
  function length(node) { return text(node).length; }
  function offset(node, at) {
    if (node.nodeType === 3) return Math.min(at, node.data.length);
    return Array.from(node.childNodes).slice(0, at).reduce((n, child) => n + length(child), 0);
  }
  function absolute(node, at) {
    const chip = (node.nodeType === 1 ? node : node.parentElement)?.closest('.prompt-reference');
    if (chip && input.contains(chip)) {
      const parent = chip.parentNode, index = Array.prototype.indexOf.call(parent.childNodes, chip);
      return absolute(parent, index) + (at ? length(chip) : 0);
    }
    let value = offset(node, at);
    while (node !== input) {
      const parent = node.parentNode; if (!parent) return null;
      for (const sibling of parent.childNodes) { if (sibling === node) break; value += length(sibling); }
      node = parent;
    }
    return value;
  }
  function selection() {
    const selected = window.getSelection();
    if (selected.rangeCount && input.contains(selected.anchorNode) && input.contains(selected.focusNode)) {
      const range = selected.getRangeAt(0); cached = [absolute(range.startContainer, range.startOffset), absolute(range.endContainer, range.endOffset)];
    }
    return cached;
  }
  function point(at, end) {
    at = Math.max(0, Math.min(at, length(input)));
    let position = 0;
    function visit(node) {
      if (node.nodeType === 3) { if (at <= position + node.data.length) return [node, at - position]; position += node.data.length; return null; }
      if (token(node) || node.nodeName === 'BR') {
        const size = length(node), parent = node.parentNode, index = Array.prototype.indexOf.call(parent.childNodes, node);
        if (at < position + size) return [parent, index + (at > position && end ? 1 : 0)];
        position += size; return null;
      }
      for (const child of node.childNodes) { const found = visit(child); if (found) return found; }
      return null;
    }
    return visit(input) || [input, input.childNodes.length];
  }
  function setSelection(start, end = start) {
    cached = [Math.max(0, Math.min(start, length(input))), Math.max(0, Math.min(end, length(input)))];
    const a = point(cached[0], false), b = point(cached[1], true), range = document.createRange();
    range.setStart(...a); range.setEnd(...b); const selected = window.getSelection(); selected.removeAllRanges(); selected.addRange(range);
  }
  function referencesIn(value) {
    return Array.from(value.matchAll(referenceTokens('[@＠]当前画面')), match => {
      const current = match[1] === undefined, reference = current ? null : getReferences().find(r => r.mentionId === Number(match[1]));
      return { match, current, reference };
    }).filter(item => item.current || item.reference);
  }
  function fragment(value) {
    const result = document.createDocumentFragment(); let start = 0;
    for (const { match, current, reference } of referencesIn(value)) {
      result.append(document.createTextNode(value.slice(start, match.index)));
      const chip = document.createElement('span'); chip.className = 'prompt-reference'; chip.contentEditable = 'false';
      chip.dataset.label = match[0];
      if (current) chip.dataset.source = 'current'; else chip.dataset.referenceId = reference.mentionId;
      chip.title = current ? '点击生成时读取 PS 当前画面' : reference.name; chip.setAttribute('aria-label', current ? '@当前画面' : '@参考图' + reference.mentionId);
      const image = referenceImage(current ? currentReference : reference, current);
      const remove = document.createElement('button'); remove.type = 'button'; remove.className = 'prompt-reference-remove'; remove.textContent = '×'; remove.tabIndex = -1;
      remove.title = '删除引用'; remove.setAttribute('aria-label', '删除' + match[0].replace(/^[@＠]/, '') + '引用');
      remove.addEventListener('pointerdown', event => event.preventDefault());
      remove.addEventListener('click', event => {
        event.preventDefault(); event.stopPropagation();
        if (!editable() || remove.disabled || composing || !input.contains(chip)) return;
        const parent = chip.parentNode, index = Array.prototype.indexOf.call(parent.childNodes, chip), at = absolute(parent, index);
        replaceDeleted(at, at + length(chip), 'deleteContentBackward');
      });
      chip.append(image, remove); result.append(chip);
      start = match.index + match[0].length;
    }
    result.append(document.createTextNode(value.slice(start))); return result;
  }
  function referenceImage(reference, current) {
    const image = document.createElement(reference?.dataUrl ? 'img' : 'span');
    if (reference?.dataUrl) { image.src = reference.dataUrl; image.alt = ''; if (current) image.className = 'current-image-thumbnail'; }
    else { image.className = 'current-image-icon'; image.textContent = 'PS'; image.setAttribute('aria-hidden', 'true'); }
    return image;
  }
  function setCurrentReference(reference) {
    if ((currentReference?.dataUrl || '') === (reference?.dataUrl || '')) return;
    currentReference = reference?.dataUrl ? reference : null;
    // Replace only the noneditable image, leaving the caret, text and undo
    // checkpoints intact when the asynchronous canvas preview arrives.
    for (const chip of input.querySelectorAll('.prompt-reference[data-source="current"]')) chip.firstChild.replaceWith(referenceImage(currentReference, true));
  }
  function referenceAt(position) {
    return Array.from(input.querySelectorAll('.prompt-reference')).some(chip => {
      const parent = chip.parentNode, index = Array.prototype.indexOf.call(parent.childNodes, chip);
      const start = absolute(parent, index); return position >= start && position < start + length(chip);
    });
  }
  // Read the actual glyph location without moving the selection, inserting a
  // marker, focusing the editor, or changing its scroll/undo state.
  function rangeRect(start, end = start + 1) {
    const a = point(start, false), b = point(end, true), range = document.createRange();
    range.setStart(...a); range.setEnd(...b);
    const bounds = input.getBoundingClientRect();
    const rect = Array.from(range.getClientRects()).find(r => r.height > 0) || range.getBoundingClientRect();
    if (!rect.height || rect.bottom <= bounds.top || rect.top >= bounds.bottom) return null;
    return { x: Math.max(bounds.left, Math.min(rect.left, bounds.right - 1)), y: Math.max(rect.top, bounds.top), width: Math.max(1, rect.width), height: Math.min(rect.bottom, bounds.bottom) - Math.max(rect.top, bounds.top) };
  }
  function render(value, restore = true) { const selected = restore ? selection().slice() : [value.length, value.length]; input.replaceChildren(fragment(value)); input.dataset.empty = String(!value.length); cached = selected; if (document.activeElement === input) setSelection(...selected); }
  function refresh(force = false) {
    if (composing) { pendingRefresh = pendingRefresh || force; return; }
    force = force || pendingRefresh; pendingRefresh = false;
    const value = text(input), expected = referencesIn(value).map(({ match }) => match[0]);
    const actual = Array.from(input.querySelectorAll('.prompt-reference')).map(n => n.dataset.label);
    if (force || JSON.stringify(expected) !== JSON.stringify(actual)) render(value);
    input.dataset.empty = String(!value.length);
  }
  function referenceIds() {
    return Array.from(new Set([text(input), ...history.map(state => state.value)].flatMap(value => Array.from(value.matchAll(referenceTokens('', true)), match => Number(match[2])))));
  }
  // Rewrite every checkpoint along with the current text, preserving image
  // identity even when a removed image's ordinal is reused by another image.
  function transformReferenceIds(resolve, beforeRender) {
    const shift = state => {
      const changes = Array.from(state.value.matchAll(referenceTokens('', true)), match => {
        if (Number(match[2]) === 0) return { start: match.index, end: match.index + match[0].length, replacement: match[0] };
        const id = resolve(Number(match[2]));
        if (id !== null && (!Number.isInteger(id) || id < 1 || id > 1000000000)) throw new Error('参考图编号无效，请先移除提示词中的失效引用。');
        return { start: match.index, end: match.index + match[0].length, replacement: id === null ? removedLabel : match[1] + id };
      });
      const position = at => {
        let delta = 0;
        for (const change of changes) {
          if (at <= change.start) break;
          if (at < change.end) return change.start + delta + Math.min(at - change.start, change.replacement.length);
          delta += change.replacement.length - (change.end - change.start);
        }
        return at + delta;
      };
      let start = 0, value = '';
      for (const change of changes) { value += state.value.slice(start, change.start) + change.replacement; start = change.end; }
      return { value: value + state.value.slice(start), selected: state.selected.map(position) };
    };
    if (composing) throw new Error('请先完成中文输入，再添加当前画面。');
    const current = shift({ value: text(input), selected: selection().slice() }), nextHistory = history.map(shift);
    beforeRender();
    history = nextHistory; lastTyping = 0;
    render(current.value, false); cached = current.selected;
    if (document.activeElement === input) setSelection(...cached);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  }
  function shiftReferenceIds(amount = 1, beforeRender = () => {}) { transformReferenceIds(id => id + amount, beforeRender); }
  function remapReferenceIds(mapping, beforeRender = () => {}) { transformReferenceIds(id => Object.prototype.hasOwnProperty.call(mapping, id) ? mapping[id] : id, beforeRender); }
  function record(event = {}) {
    if (composing) return;
    const value = text(input), previous = history[historyAt], selected = selection().slice();
    if (previous && previous.value === value) { previous.selected = selected; return; }
    history.splice(historyAt + 1);
    const now = Date.now(), typing = event.inputType === 'insertText';
    if (typing && lastTyping && now - lastTyping < 750 && historyAt > 0) history[historyAt] = { value, selected };
    else { history.push({ value, selected }); historyAt++; }
    if (history.length > 100) { history.shift(); historyAt--; }
    lastTyping = typing ? now : 0;
  }
  function undo(direction) {
    const target = historyAt + direction; if (target < 0 || target >= history.length) return;
    historyAt = target; const saved = history[historyAt]; render(saved.value, false); focus(); setSelection(...saved.selected); lastTyping = 0;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  }
  function editable() { return !input.disabled && !input.readOnly && input.isContentEditable; }
  function replaceDeleted(start, end, inputType) {
    input.setRangeText('', start, end);
    input.dispatchEvent(new InputEvent('input', { bubbles: true, inputType }));
  }
  function deleteReference(inputType, targets = []) {
    if (!editable() || composing) return false;
    let [start, end] = selection();
    const target = targets[0];
    if (target && input.contains(target.startContainer) && input.contains(target.endContainer)) {
      start = absolute(target.startContainer, target.startOffset); end = absolute(target.endContainer, target.endOffset);
    }
    const from = start, to = end, collapsed = from === to, backward = /Backward$/.test(inputType), forward = /Forward$/.test(inputType);
    let found = false;
    for (const chip of input.querySelectorAll('.prompt-reference')) {
      const parent = chip.parentNode, index = Array.prototype.indexOf.call(parent.childNodes, chip), left = absolute(parent, index), right = left + length(chip);
      const intersects = collapsed ? (from > left && from < right) || (backward && from === right) || (forward && from === left) : left < to && right > from;
      if (intersects) { start = Math.min(start, left); end = Math.max(end, right); found = true; }
    }
    if (!found) return false;
    replaceDeleted(start, end, inputType); return true;
  }
  Object.defineProperties(input, {
    value: { get: () => text(input), set: value => { render(String(value), false); history = [{ value: text(input), selected: cached.slice() }]; historyAt = 0; lastTyping = 0; } },
    placeholder: { get: () => input.dataset.placeholder, set: value => { input.dataset.placeholder = value; } },
    selectionStart: { get: () => selection()[0], set: value => setSelection(value, Math.max(value, selection()[1])) },
    selectionEnd: { get: () => selection()[1], set: value => setSelection(Math.min(value, selection()[0]), value) }
  });
  input.setSelectionRange = setSelection;
  input.focus = options => { const saved = selection().slice(); focus(options); setSelection(...saved); };
  input.setRangeText = (replacement, start = selection()[0], end = selection()[1], mode = 'end') => {
    const value = text(input), next = value.slice(0, start) + replacement + value.slice(end), caret = start + replacement.length;
    if (history[historyAt]) history[historyAt].selected = [start, end];
    render(next, false); focus();
    setSelection(mode === 'start' ? start : caret, mode === 'select' ? caret : mode === 'start' ? start : caret); refresh();
    record();
  };
  input.addEventListener('input', event => { refresh(); record(event); });
  input.addEventListener('keydown', event => {
    if (!editable()) {
      if (['Backspace', 'Delete'].includes(event.key) || ((event.ctrlKey || event.metaKey) && ['z', 'y'].includes(event.key.toLowerCase()))) event.preventDefault();
      return;
    }
    if (composing || event.isComposing || event.keyCode === 229) return;
    if (!event.ctrlKey && !event.metaKey && !event.altKey && !(event.shiftKey && event.key === 'Delete') && ['Backspace', 'Delete'].includes(event.key)) {
      if (deleteReference(event.key === 'Backspace' ? 'deleteContentBackward' : 'deleteContentForward')) { event.preventDefault(); event.stopPropagation(); }
      return;
    }
    if (composing || event.isComposing || !(event.ctrlKey || event.metaKey) || event.altKey) return;
    const key = event.key.toLowerCase(); if (!['z', 'y'].includes(key)) return;
    event.preventDefault(); event.stopPropagation(); undo(key === 'y' || event.shiftKey ? 1 : -1);
  });
  input.addEventListener('compositionstart', () => { composing = true; });
  input.addEventListener('compositionend', () => { composing = false; refresh(); record(); });
  input.addEventListener('beforeinput', event => {
    if (!editable()) { event.preventDefault(); return; }
    if (composing || event.isComposing || !event.cancelable) return;
    if (event.inputType?.startsWith('delete') && deleteReference(event.inputType, event.getTargetRanges?.() || [])) { event.preventDefault(); return; }
    if (['insertParagraph', 'insertLineBreak'].includes(event.inputType)) { event.preventDefault(); input.setRangeText('\n'); input.dispatchEvent(new Event('input', { bubbles: true })); }
  });
  input.addEventListener('paste', event => {
    if (!editable()) { event.preventDefault(); return; }
    if (Array.from(event.clipboardData?.items || []).some(item => item.kind === 'file')) return;
    const value = event.clipboardData?.getData('text/plain'); if (!value) return;
    event.preventDefault(); input.setRangeText(value); input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  input.addEventListener('copy', event => {
    const [start, end] = selection(); if (start === end || !event.clipboardData) return;
    event.preventDefault(); event.clipboardData.setData('text/plain', text(input).slice(start, end));
  });
  document.addEventListener('selectionchange', selection); input.addEventListener('blur', selection);
  textarea.replaceWith(input); input.value = textarea.value;
  return { input, refresh, referenceAt, referenceIds, shiftReferenceIds, remapReferenceIds, setCurrentReference, rangeRect };
}
