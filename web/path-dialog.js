'use strict';
(() => {
  const dialog = document.createElement('dialog');
  dialog.className = 'path-dialog';
  dialog.setAttribute('aria-labelledby', 'path-dialog-title');
  dialog.innerHTML = '<form><h2 id="path-dialog-title"></h2><label for="path-dialog-input"></label><div class="path-dialog-field"><input id="path-dialog-input" type="text" spellcheck="false" autocomplete="off"><button type="button" data-action="browse">浏览…</button></div><p role="alert" hidden></p><div class="path-dialog-actions"><button type="button" data-action="cancel">取消</button><button type="submit" class="primary"></button></div></form>';
  document.body.append(dialog);
  const form = dialog.querySelector('form'), field = dialog.querySelector('input'), error = dialog.querySelector('[role="alert"]');
  const browse = form.querySelector('[data-action="browse"]'), cancel = form.querySelector('[data-action="cancel"]'), apply = form.querySelector('[type="submit"]');
  let options, pending = false;
  function setPending(next) { pending = next; browse.disabled = cancel.disabled = apply.disabled = field.disabled = next; }
  async function run(action) {
    setPending(true);
    error.hidden = true;
    try { await action(); }
    catch (reason) { error.textContent = reason.message || String(reason); error.hidden = false; }
    finally { setPending(false); if (dialog.open) field.focus({preventScroll:true}); }
  }
  browse.onclick = () => run(async () => {
    const chosen = await options.browse(field.value.trim());
    if (typeof chosen === 'string' && chosen) field.value = chosen;
  });
  cancel.onclick = () => dialog.close();
  dialog.addEventListener('cancel', event => {event.preventDefault();event.stopPropagation();if(!pending)dialog.close();});
  dialog.addEventListener('keydown', event => {if(event.key==='Escape')event.stopPropagation();});
  form.onsubmit = event => {
    event.preventDefault();
    if (!pending) run(async () => { await options.apply(field.value.trim()); dialog.close(); });
  };
  window.aiFillPathDialog = configuration => {
    if (dialog.open) return;
    options = configuration;
    dialog.querySelector('h2').textContent = options.title;
    dialog.querySelector('label').textContent = options.label;
    field.value = options.value || '';
    field.placeholder = options.placeholder || '';
    field.required = !!options.required;
    apply.textContent = options.action;
    error.hidden = true;
    dialog.showModal();
    field.focus({preventScroll:true});
  };
})();
