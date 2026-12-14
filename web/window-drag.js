'use strict';
(() => {
  const controls = [
    'button', 'input', 'select', 'textarea', 'label', 'summary', 'a',
    '[contenteditable]:not([contenteditable="false"])', '[draggable="true"]', '[data-no-window-drag]',
    '[role="button"]', '[role="textbox"]', '[role="combobox"]',
    '[role="listbox"]', '[role="menu"]', '[role="dialog"]'
  ].join(',');

  function bind({ surface, start, move, end }) {
    let pointer, hover;
    function candidate(target) {
      if (!(target instanceof Element)) return null;
      const region = surface(target);
      const control = target.closest(controls);
      return region && !(control && region.contains(control)) ? region : null;
    }
    function highlight(target) {
      hover?.classList.remove('window-drag-hit');
      hover = candidate(target) ? target : null;
      hover?.classList.add('window-drag-hit');
    }
    function finish(event) {
      if (!pointer || (event.pointerId !== undefined && event.pointerId !== pointer.id)) return;
      const { id, target, active } = pointer;
      pointer = null;
      if (target.hasPointerCapture(id)) target.releasePointerCapture(id);
      if (active) end?.();
    }
    document.addEventListener('pointerover', event => highlight(event.target));
    document.addEventListener('pointerout', event => { if (!event.relatedTarget) highlight(null); });
    document.addEventListener('pointerdown', event => {
      if (pointer || !event.isPrimary || event.button !== 0 || event.defaultPrevented) return;
      const region = candidate(event.target);
      if (!region) return;
      pointer = { id: event.pointerId, target: event.target, region, x: event.clientX, y: event.clientY, active: false };
      pointer.target.setPointerCapture(pointer.id);
      event.preventDefault();
    });
    window.addEventListener('pointermove', event => {
      if (!pointer || event.pointerId !== pointer.id) return;
      if (!(event.buttons & 1) || candidate(pointer.target) !== pointer.region) {
        finish(event);
        return;
      }
      const dx = event.clientX - pointer.x, dy = event.clientY - pointer.y;
      if (!pointer.active) {
        if (Math.max(Math.abs(dx), Math.abs(dy)) < 4) return;
        pointer.active = true;
        start(pointer.region, pointer.x, pointer.y);
      }
      move?.(dx, dy);
    }, true);
    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture', 'blur']) {
      window.addEventListener(type, finish, true);
    }
  }

  window.aiFillWindowDrag = { bind };
})();
