'use strict';
function createReferenceReorder({ list, selector, getItems, blocked, move, onError }) {
  const type = 'application/x-recast-reference';
  let dragged = null, fromControl = false;
  const cardAt = target => target?.closest?.(selector);
  function clear() {
    dragged = null;
    for (const card of list.querySelectorAll(selector)) card.classList.remove('reference-dragging', 'reorder-before', 'reorder-after');
  }
  function targetAt(event) {
    const cards = Array.from(list.querySelectorAll(selector)), card = cardAt(event.target);
    if (!cards.length || (card && !list.contains(card))) return null;
    const target = card || cards[cards.length - 1], rect = target.getBoundingClientRect();
    const vertical = list.dataset.managerAxis === 'y';
    const after = !card || (vertical ? event.clientY >= rect.top + rect.height / 2 : event.clientX >= rect.left + rect.width / 2);
    let from = getItems().indexOf(dragged), to = cards.indexOf(target) + (after ? 1 : 0);
    if (to > from) to--;
    return { target, after, from, to };
  }
  list.addEventListener('pointerdown', event => { fromControl = !!event.target.closest?.('button'); });
  list.addEventListener('dragstart', event => {
    const card = cardAt(event.target), cards = Array.from(list.querySelectorAll(selector));
    if (!card || blocked() || fromControl || event.target.closest?.('button')) { event.preventDefault(); return; }
    dragged = getItems()[cards.indexOf(card)];
    if (!dragged || !event.dataTransfer) { clear(); event.preventDefault(); return; }
    event.stopPropagation(); event.dataTransfer.clearData(); event.dataTransfer.effectAllowed = 'move'; event.dataTransfer.setData(type, 'move');
    card.classList.add('reference-dragging');
  });
  list.addEventListener('dragover', event => {
    if (!dragged) return;
    event.preventDefault(); event.stopPropagation();
    event.dataTransfer.dropEffect = blocked() ? 'none' : 'move';
    for (const card of list.querySelectorAll(selector)) card.classList.remove('reorder-before', 'reorder-after');
    if (blocked()) return;
    const at = targetAt(event); if (at && at.from !== at.to) at.target.classList.add(at.after ? 'reorder-after' : 'reorder-before');
    const bounds = list.getBoundingClientRect();
    if(list.dataset.managerAxis==='y'){
      if(event.clientY<bounds.top+24)list.scrollTop-=14;else if(event.clientY>bounds.bottom-24)list.scrollTop+=14;
    }else{
      if (event.clientX < bounds.left + 24) list.scrollLeft -= 14;
      else if (event.clientX > bounds.right - 24) list.scrollLeft += 14;
    }
  });
  list.addEventListener('drop', event => {
    if (!dragged) return;
    event.preventDefault(); event.stopPropagation();
    const at = targetAt(event); clear();
    if (blocked() || !at || at.from < 0 || at.from === at.to) return;
    try { move(at.from, at.to); } catch (error) { onError(error); }
  });
  list.addEventListener('keydown', event => {
    const card = cardAt(event.target);
    if (!card || event.target !== card || !event.altKey || !['ArrowLeft', 'ArrowRight', ...(list.dataset.managerAxis==='y'?['ArrowUp','ArrowDown']:[])].includes(event.key)) return;
    event.preventDefault(); event.stopPropagation();
    if (blocked()) return;
    const from = Array.from(list.querySelectorAll(selector)).indexOf(card), to = from + (['ArrowLeft','ArrowUp'].includes(event.key) ? -1 : 1);
    if (from < 0 || to < 0 || to >= getItems().length) return;
    try { move(from, to); list.querySelectorAll(selector)[to]?.focus(); } catch (error) { onError(error); }
  });
  document.addEventListener('dragenter', event => { if (dragged) event.stopImmediatePropagation(); });
  document.addEventListener('dragover', event => {
    if (!dragged) return;
    event.preventDefault(); event.stopImmediatePropagation(); event.dataTransfer.dropEffect = 'none';
    for (const card of list.querySelectorAll(selector)) card.classList.remove('reorder-before', 'reorder-after');
  });
  document.addEventListener('drop', event => { if (dragged) { event.preventDefault(); event.stopImmediatePropagation(); clear(); } });
  document.addEventListener('dragend', clear); window.addEventListener('blur', clear);
  return { clear };
}
