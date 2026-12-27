'use strict';
(() => {
  const PHASES = Object.freeze([
    'idle',
    'queued',
    'generating',
    'waiting',
    'placing',
    'done',
    'paused',
    'failed',
    'partial'
  ]);
  const PHASE_SET = new Set(PHASES);

  const ICONS = {
    spin: '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></svg>',
    ok: '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 13l4 4L19 7"/></svg>',
    target: '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="5"/><path d="M12 3v3M12 18v3M3 12h3M18 12h3"/></svg>',
    dots: '<svg viewBox="0 0 24 24" width="15" height="15" fill="currentColor" aria-hidden="true"><circle cx="6" cy="12" r="1.7"/><circle cx="12" cy="12" r="1.7"/><circle cx="18" cy="12" r="1.7"/></svg>'
  };

  function iconKeyFor(phase) {
    if (phase === 'done' || phase === 'partial') return 'ok';
    if (phase === 'paused') return 'target';
    if (phase === 'failed') return 'dots';
    return 'spin';
  }

  function safeText(value) {
    return typeof value === 'string' ? value.trim() : value == null ? '' : String(value).trim();
  }

  function safeThumbnail(value) {
    const src = safeText(value);
    if (!src) return '';
    if (/^data:image\/(?:png|jpeg|jpg|webp|gif);base64,/i.test(src)) return src;
    return '';
  }

  function normalizeProgress(value) {
    if (value === null || value === undefined || value === '') return null;
    const num = Number(value);
    if (!Number.isFinite(num)) return null;
    return Math.max(0, Math.min(1, num));
  }

  function normalizeState(input) {
    const raw = input && typeof input === 'object' ? input : {};
    const phase = PHASE_SET.has(raw.phase) ? raw.phase : 'idle';
    return {
      phase,
      text: safeText(raw.text),
      detail: safeText(raw.detail),
      action: safeText(raw.action),
      target: safeText(raw.target),
      progress: normalizeProgress(raw.progress),
      thumbnail: safeThumbnail(raw.thumbnail)
    };
  }

  let current = normalizeState(null);
  let mounted = null;

  function createEl(tag, id, className) {
    const el = document.createElement(tag);
    if (id) el.id = id;
    if (className) el.className = className;
    return el;
  }

  function dispatchAction(event) {
    if (event) {
      event.preventDefault();
      event.stopPropagation();
    }
    if (!current.action) return;
    window.dispatchEvent(new CustomEvent('link-status-action', {
      detail: { ...current }
    }));
  }

  function ensureMounted() {
    if (!mounted) mounted = {};

    // 1. Collapsed capsule status strip inside #taskbar-rest-bar
    const restBar = document.getElementById('taskbar-rest-bar');
    if (restBar && !mounted.pillStatus) {
      const pillStatus = createEl('div', 'link-pill-status', 'link-pill-status');
      pillStatus.hidden = true;
      pillStatus.setAttribute('role', 'status');
      pillStatus.setAttribute('aria-live', 'polite');

      const pillIcon = createEl('span', 'link-pill-icon', 'link-pill-icon');
      pillIcon.setAttribute('aria-hidden', 'true');
      const pillText = createEl('span', 'link-pill-text', 'link-pill-text');
      const pillMeta = createEl('span', 'link-pill-meta', 'link-pill-meta');
      pillMeta.hidden = true;
      const pillThumb = createEl('img', 'link-pill-thumb', 'link-pill-thumb');
      pillThumb.alt = '';
      pillThumb.hidden = true;
      const pillAction = createEl('button', 'link-pill-action', 'link-pill-action');
      pillAction.type = 'button';
      pillAction.hidden = true;
      pillAction.addEventListener('click', dispatchAction);

      pillStatus.addEventListener('click', event => {
        if (event.target === pillAction || (pillAction.contains && pillAction.contains(event.target))) return;
        window.aiFillResting?.restore?.(false);
      });

      pillStatus.append(pillIcon, pillText, pillMeta, pillThumb, pillAction);

      const pillProgress = createEl('div', 'link-pill-progress', 'link-pill-progress');
      pillProgress.hidden = true;
      pillProgress.setAttribute('role', 'progressbar');
      pillProgress.setAttribute('aria-label', '任务进度');
      pillProgress.setAttribute('aria-valuemin', '0');
      pillProgress.setAttribute('aria-valuemax', '100');

      restBar.append(pillStatus, pillProgress);
      mounted.restBar = restBar;
      mounted.pillStatus = pillStatus;
      mounted.pillIcon = pillIcon;
      mounted.pillText = pillText;
      mounted.pillMeta = pillMeta;
      mounted.pillThumb = pillThumb;
      mounted.pillAction = pillAction;
      mounted.pillProgress = pillProgress;
    }

    // 2. Expanded taskbar target badge & inline status strip
    const taskbar = document.querySelector('.taskbar');
    if (taskbar && !mounted.targetBadge) {
      const targetBadge = createEl('div', 'link-target-badge', 'link-target-badge');
      targetBadge.hidden = true;
      const targetIcon = createEl('span', '', 'link-target-icon');
      targetIcon.setAttribute('aria-hidden', 'true');
      targetIcon.innerHTML = ICONS.target;
      const targetText = createEl('span', 'link-target-text', 'link-target-text');
      targetBadge.append(targetIcon, targetText);

      const topBar = taskbar.querySelector('.composer-top');
      if (topBar) topBar.prepend(targetBadge);
      else taskbar.prepend(targetBadge);

      const compStatus = createEl('div', 'link-composer-status', 'link-composer-status');
      compStatus.hidden = true;
      compStatus.setAttribute('role', 'status');
      compStatus.setAttribute('aria-live', 'polite');

      const compIcon = createEl('span', 'link-composer-icon', 'link-status-icon');
      compIcon.setAttribute('aria-hidden', 'true');
      const compText = createEl('span', 'link-composer-text', 'link-status-text');
      const compDetail = createEl('span', 'link-composer-detail', 'link-status-detail');
      compDetail.hidden = true;
      const compThumb = createEl('img', 'link-composer-thumb', 'link-status-thumb');
      compThumb.alt = '';
      compThumb.hidden = true;
      const compAction = createEl('button', 'link-composer-action', 'link-status-action');
      compAction.type = 'button';
      compAction.hidden = true;
      compAction.addEventListener('click', dispatchAction);

      const compProgress = createEl('div', 'link-composer-progress', 'link-composer-progress');
      compProgress.hidden = true;
      compProgress.setAttribute('role', 'progressbar');
      compProgress.setAttribute('aria-label', '任务进度');
      compProgress.setAttribute('aria-valuemin', '0');
      compProgress.setAttribute('aria-valuemax', '100');

      compStatus.append(compIcon, compText, compDetail, compThumb, compAction, compProgress);

      const controls = taskbar.querySelector('.composer-controls');
      if (controls && controls.parentNode === taskbar) taskbar.insertBefore(compStatus, controls);
      else taskbar.append(compStatus);

      mounted.taskbar = taskbar;
      mounted.targetBadge = targetBadge;
      mounted.targetText = targetText;
      mounted.compStatus = compStatus;
      mounted.compIcon = compIcon;
      mounted.compText = compText;
      mounted.compDetail = compDetail;
      mounted.compThumb = compThumb;
      mounted.compAction = compAction;
      mounted.compProgress = compProgress;
    }

    return mounted;
  }

  function applyProgress(el, progress) {
    if (!el) return;
    if (progress === null) {
      el.hidden = true;
      el.removeAttribute('aria-valuenow');
      el.style.removeProperty('--link-progress');
      return;
    }
    el.hidden = false;
    el.style.setProperty('--link-progress', String(progress));
    el.setAttribute('aria-valuenow', String(Math.round(progress * 100)));
  }

  function render(next) {
    current = normalizeState(next);
    const ui = ensureMounted();
    const active = current.phase !== 'idle';
    const iconSvg = ICONS[iconKeyFor(current.phase)];

    if (ui.restBar) {
      ui.restBar.dataset.linkPhase = current.phase;
      ui.restBar.classList.toggle('link-status-active', active);
      ui.pillStatus.hidden = !active;
      ui.pillStatus.dataset.linkPhase = current.phase;
      ui.pillIcon.innerHTML = iconSvg;
      ui.pillText.textContent = current.text;
      const metaText = current.detail || current.target;
      ui.pillMeta.textContent = metaText;
      ui.pillMeta.hidden = !metaText;
      ui.pillStatus.title = [current.text, current.detail, current.target].filter(Boolean).join(' · ');

      if (current.thumbnail) {
        ui.pillThumb.src = current.thumbnail;
        ui.pillThumb.hidden = false;
      } else {
        ui.pillThumb.removeAttribute('src');
        ui.pillThumb.hidden = true;
      }

      ui.pillAction.textContent = current.action;
      ui.pillAction.hidden = !current.action;
      applyProgress(ui.pillProgress, active ? current.progress : null);
    }

    if (ui.taskbar) {
      ui.taskbar.dataset.linkPhase = current.phase;
      ui.targetText.textContent = current.target;
      ui.targetBadge.title = current.target;
      ui.targetBadge.hidden = !current.target;

      ui.compStatus.hidden = !active;
      ui.compStatus.dataset.linkPhase = current.phase;
      ui.compIcon.innerHTML = iconSvg;
      ui.compText.textContent = current.text;
      ui.compDetail.textContent = current.detail;
      ui.compDetail.hidden = !current.detail;

      if (current.thumbnail) {
        ui.compThumb.src = current.thumbnail;
        ui.compThumb.hidden = false;
      } else {
        ui.compThumb.removeAttribute('src');
        ui.compThumb.hidden = true;
      }

      ui.compAction.textContent = current.action;
      ui.compAction.hidden = !current.action;
      applyProgress(ui.compProgress, active ? current.progress : null);
    }

    return { ...current };
  }

  window.LinkShell = {
    PHASES,
    render,
    state: () => ({ ...current })
  };

  // Mount idle shell cleanly without fabricating status or buttons.
  render(current);
})();
