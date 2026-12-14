'use strict';
// Keep each select's value, form semantics and focus. Only its popup is custom.
(() => {
  const menu = document.createElement('div'); menu.className = 'liquid-select-menu'; menu.id = 'liquid-select-menu';
  menu.setAttribute('role', 'listbox'); menu.hidden = true; document.body.append(menu);
  let owner = null, active = -1, choices = [], typeahead = '', typedAt = 0, frame = 0, composing = false, pointerOnMenu = false, pointerTimer = 0;
  const isModel = select => select.id === 'model' || select.id === 'modelPreset';
  function modelBrand(option) {
    const id = (option?.value || '').replace(/^(flowith|designflow):/,'').toLowerCase();
    if (id.startsWith('local:libtv:')) return 'libtv';
    if (/(^|[:_-])(seedream|jimeng|dreamina)(?=$|[:_.-])/.test(id)) return 'jimeng';
    return id.startsWith('gemini-') ? 'gemini' : id.startsWith('gpt-') ? 'openai' : 'custom';
  }
  function syncModels() {
    for (const select of document.querySelectorAll('select#model, select#modelPreset')) select.dataset.modelBrand = modelBrand(select.selectedOptions[0]);
  }
  function targetSelect(event) { return event.target && event.target.closest ? event.target.closest('select') : null; }
  function selectable(option) { return !option.disabled && !option.closest('optgroup[disabled]') && !option.hidden; }
  function eventInsideMenu(event) {
    if (menu.contains(event.target) || event.composedPath?.().includes(menu)) return true;
    const rect = menu.getBoundingClientRect();
    return !menu.hidden && event.clientX >= rect.left && event.clientX <= rect.right && event.clientY >= rect.top && event.clientY <= rect.bottom;
  }
  function close() {
    setMenuPointer(false);
    if (owner) { owner.setAttribute('aria-expanded', 'false'); owner.removeAttribute('aria-activedescendant'); }
    owner = null; menu.hidden = true; menu.replaceChildren(); choices = []; active = -1; composing = false;
  }
  function setMenuPointer(active, timedOut = false) {
    pointerOnMenu = active;
    if (pointerTimer) { clearTimeout(pointerTimer); pointerTimer = 0; }
    if (window.chrome && chrome.webview) chrome.webview.postMessage({command:'popup-pointer-state',data:{active,timedOut}});
    // A pointerup can be swallowed when Chromium hands scrollbar capture to
    // the host window. Never let that leave focus-loss suppression stuck.
    if (active) pointerTimer = setTimeout(() => setMenuPointer(false, true), 3000);
  }
  function position() {
    if (!owner) return;
    // A scroll on this portalled list bubbles to document and schedules a
    // relayout. Keep the user's scroll offset while measuring the natural
    // height; switching to height:auto/overflow:hidden can otherwise clamp
    // scrollTop to zero before the final constrained height is restored.
    const previousScrollTop = menu.scrollTop;
    const rect = owner.getBoundingClientRect();
    if (owner.disabled || owner.multiple || owner.size > 1 || !rect.width || !rect.height || !owner.getClientRects().length) { close(); return; }
    // The popup is portalled to body, so ancestor overflow clips the trigger,
    // not the popup. Use ancestors only to confirm/anchor a visible trigger;
    // use the WebView viewport for popup bounds.
    const viewportHeight = Math.max(0, Math.min(innerHeight, document.documentElement.clientHeight || innerHeight));
    const viewportWidth = Math.max(0, Math.min(innerWidth, document.documentElement.clientWidth || innerWidth));
    let visibleTop = Math.max(0, rect.top), visibleBottom = Math.min(viewportHeight, rect.bottom), visibleLeft = Math.max(0, rect.left), visibleRight = Math.min(viewportWidth, rect.right);
    for (let parent = owner.parentElement; parent && parent !== document.body; parent = parent.parentElement) {
      const style = getComputedStyle(parent), bounds = parent.getBoundingClientRect();
      if (/(auto|scroll|hidden|clip)/.test(style.overflowY)) { visibleTop = Math.max(visibleTop, bounds.top); visibleBottom = Math.min(visibleBottom, bounds.bottom); }
      if (/(auto|scroll|hidden|clip)/.test(style.overflowX)) { visibleLeft = Math.max(visibleLeft, bounds.left); visibleRight = Math.min(visibleRight, bounds.right); }
    }
    if (visibleTop >= visibleBottom || visibleLeft >= visibleRight) { close(); return; }
    const margin = 9, gap = 7;
    const anchorTop = Math.max(rect.top, visibleTop), anchorBottom = Math.min(rect.bottom, visibleBottom);
    const above = anchorTop - margin - gap, below = viewportHeight - anchorBottom - margin - gap;
    const model = isModel(owner);
    menu.style.width = Math.min(viewportWidth - margin * 2, Math.min(model ? 320 : 208, Math.max(rect.width, model ? 210 : 156))) + 'px';
    // Measure the rendered rows and the menu's own padding/border. The old
    // count*38+12 estimate omitted two border pixels, forcing short menus to
    // scroll even when every choice fit in the viewport.
    menu.style.height = 'auto'; menu.style.maxHeight = 'none'; menu.style.overflowY = 'hidden';
    const menuStyle = getComputedStyle(menu);
    const borderHeight = (parseFloat(menuStyle.borderTopWidth) || 0) + (parseFloat(menuStyle.borderBottomWidth) || 0);
    const naturalHeight = Math.ceil(menu.scrollHeight + borderHeight);
    const preferred = Math.min(288, naturalHeight);
    const placeAbove = below < preferred && above > below;
    const available = Math.max(0, Math.min(placeAbove ? above : below, viewportHeight - margin * 2));
    const height = Math.min(preferred, available);
    menu.style.height = height + 'px';
    menu.style.overflowY = naturalHeight > height ? 'auto' : 'hidden';
    menu.style.maxHeight = height + 'px';
    menu.scrollTop = Math.min(previousScrollTop, Math.max(0, menu.scrollHeight - menu.clientHeight));
    const width = menu.getBoundingClientRect().width;
    menu.style.left = Math.max(margin, Math.min(viewportWidth - width - margin, Math.max(visibleLeft, Math.min(rect.left, visibleRight - width)))) + 'px';
    menu.style.top = Math.max(margin, placeAbove ? anchorTop - gap - height : Math.min(viewportHeight - height - margin, anchorBottom + gap)) + 'px';
  }
  function highlight() {
    if (!owner) return;
    for (const [index, element] of Array.from(menu.children).entries()) {
      element.classList.toggle('is-active', index === active);
      element.setAttribute('aria-selected', String(choices[index].index === owner.selectedIndex));
    }
    if (active >= 0) {
      owner.setAttribute('aria-activedescendant', 'liquid-option-' + active);
      // Scroll this list only. scrollIntoView can move the settings page and
      // embedded Photoshop viewport, detaching the popup from its control.
      const item=menu.children[active],top=item.offsetTop,bottom=top+item.offsetHeight;
      if(top<menu.scrollTop)menu.scrollTop=top;
      else if(bottom>menu.scrollTop+menu.clientHeight)menu.scrollTop=bottom-menu.clientHeight;
    }
  }
  function choose(index) {
    if (!owner || !choices[index] || owner.disabled) { close(); return; }
    const selected = owner, value = choices[index].option.value;
    close();
    // Choosing the displayed default quantity is still an explicit preference.
    if (selected.value !== value || selected.id === 'count') { selected.value = value; selected.dispatchEvent(new Event('input', { bubbles: true })); selected.dispatchEvent(new Event('change', { bubbles: true })); }
  }
  function render() {
    if (!owner) return;
    choices = Array.from(owner.options).map((option, index) => ({ option, index })).filter(item => selectable(item.option));
    menu.replaceChildren();
    for (const [index, item] of choices.entries()) {
      const option = document.createElement('button'); option.type = 'button'; option.tabIndex = -1;
      option.id = 'liquid-option-' + index; option.className = 'liquid-select-option'; option.setAttribute('role', 'option');
      const label = document.createElement('span'); label.className = 'liquid-select-label'; label.textContent = item.option.label || item.option.textContent;
      const check = document.createElement('span'); check.className = 'liquid-select-check'; check.textContent = item.index === owner.selectedIndex ? '✓' : ''; check.setAttribute('aria-hidden', 'true');
      if (isModel(owner)) { const logo = document.createElement('span'); logo.className = 'model-logo'; logo.dataset.modelBrand = modelBrand(item.option); logo.setAttribute('aria-hidden', 'true'); option.append(logo); }
      option.append(label, check); option.onclick = () => choose(index); option.onpointermove = () => { if (active !== index) { active = index; highlight(); } }; menu.append(option);
    }
    active = Math.max(0, choices.findIndex(item => item.index === owner.selectedIndex));
    if (!choices.length) { close(); return; }
    position(); if (owner) highlight();
  }
  function open(select) {
    syncModels();
    if (select.disabled || select.multiple || select.size > 1) return;
    if (owner === select) { close(); return; }
    close(); owner = select; typeahead = ''; typedAt = 0; owner.setAttribute('aria-expanded', 'true');
    menu.setAttribute('aria-label', select.getAttribute('aria-label') || select.title || '选择选项'); menu.hidden = false;
    select.focus({ preventScroll: true }); render();
  }
  function move(direction) { if (choices.length) { active = (active + direction + choices.length) % choices.length; highlight(); } }
  function search(text, select) {
    if (!text) return;
    if (owner !== select) open(select);
    if (!owner) return;
    const now = Date.now(), lower = text.toLocaleLowerCase();
    if (now - typedAt > 650) typeahead = '';
    typeahead = typeahead === lower && lower.length === 1 ? lower : typeahead + lower; typedAt = now;
    const start = typeahead.length === 1 ? active + 1 : active;
    for (let step = 0; step < choices.length; step++) {
      const index = (start + step + choices.length) % choices.length, option = choices[index].option;
      if ((option.label || option.textContent).toLocaleLowerCase().startsWith(typeahead)) { active = index; highlight(); break; }
    }
  }
  document.addEventListener('pointerdown', event => {
    const insideMenu = eventInsideMenu(event);
    if (insideMenu && event.button === 0) setMenuPointer(true);
    else if (!insideMenu) setMenuPointer(false);
    if (event.button !== 0) return;
    const select = targetSelect(event);
    if (select && !select.multiple && select.size <= 1) { event.preventDefault(); open(select); }
    else if (!eventInsideMenu(event)) close();
  }, true);
  // Chromium's native select opens from the compatibility mouse event too.
  document.addEventListener('mousedown', event => { const select = targetSelect(event); if (event.button === 0 && select && !select.multiple && select.size <= 1) event.preventDefault(); });
  menu.addEventListener('pointerdown', event => {
    // Keep pointer interaction inside the child popup. Prevent focus from
    // moving only for an option button; the scrollbar and empty list surface
    // must retain their native pointer behavior so wheel/drag scrolling works.
    event.stopPropagation();
    if (event.target.closest?.('.liquid-select-option')) event.preventDefault();
  });
  const releaseMenuPointer = () => { if (pointerOnMenu) setMenuPointer(false); };
  document.addEventListener('pointerup', releaseMenuPointer, true);
  document.addEventListener('pointercancel', releaseMenuPointer, true);
  document.addEventListener('mouseup', releaseMenuPointer, true);
  document.addEventListener('keydown', event => {
    const select = targetSelect(event);
    if (composing || event.isComposing || event.keyCode === 229) { if (select) event.stopPropagation(); return; }
    if (event.key === 'Escape' && owner) {
      event.preventDefault(); event.stopPropagation(); if (!event.repeat) close(); return;
    }
    if (!select || select.multiple || select.size > 1 || select.disabled) return;
    if (['ArrowDown', 'ArrowUp', 'Enter', ' ', 'F4', 'Home', 'End'].includes(event.key)) {
      event.preventDefault(); event.stopPropagation();
      if (!owner || owner !== select) { open(select); return; }
      if (['Enter', ' ', 'F4'].includes(event.key)) choose(active);
      else if (event.key === 'Home' || event.key === 'End') { active = event.key === 'Home' ? 0 : choices.length - 1; highlight(); }
      else move(event.key === 'ArrowDown' ? 1 : -1);
    } else if (event.key === 'Tab') close();
    else if (!event.ctrlKey && !event.metaKey && !event.altKey && event.key.length === 1) {
      event.preventDefault(); search(event.key, select);
    }
  }, true);
  document.addEventListener('compositionstart', event => { if (targetSelect(event)) { composing = true; typeahead = ''; typedAt = 0; } }, true);
  document.addEventListener('compositionend', event => { const select = targetSelect(event); composing = false; if (select && !select.disabled && !select.multiple && select.size <= 1) search(event.data, select); }, true);
  document.addEventListener('change', event => { if (targetSelect(event)) syncModels(); if (event.target === owner) render(); });
  document.addEventListener('focusin', event => { if (owner && event.target !== owner && !menu.contains(event.target) && !pointerOnMenu) close(); });
  function relayout() { if (owner && !frame) frame = requestAnimationFrame(() => { frame = 0; position(); }); }
  window.addEventListener('resize', relayout); document.addEventListener('scroll', relayout, true); window.addEventListener('blur', () => { if (!pointerOnMenu) close(); });
  const observer = new MutationObserver(records => { syncModels(); if (owner && records.some(record => record.target === owner || owner.contains(record.target))) render(); });
  for (const select of document.querySelectorAll('select')) {
    if (select.multiple || select.size > 1) continue;
    select.classList.add('liquid-select'); select.setAttribute('aria-haspopup', 'listbox'); select.setAttribute('aria-expanded', 'false'); select.setAttribute('aria-controls', menu.id);
    observer.observe(select, { attributes: true, attributeFilter: ['disabled', 'hidden', 'label', 'value', 'selected', 'multiple', 'size'], childList: true, subtree: true, characterData: true });
  }
  if (window.chrome && chrome.webview) chrome.webview.addEventListener('message', event => {
    syncModels();
    // The native focus notification can race the WebView pointer-state
    // message during scrollbar capture. The local pointer guard is already
    // set synchronously in pointerdown, so it is authoritative for this turn.
    if ((event.data.taskbarFocused === false && !event.data.popupInteractionProtected && !pointerOnMenu) || event.data.uiAppearance) close();
  });
  syncModels();
  window.aiFillSelects = { close, sync: syncModels, modelBrand, isOpen: () => !!owner, containsEvent: eventInsideMenu, pointerActive: () => pointerOnMenu };
})();
