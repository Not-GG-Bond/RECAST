'use strict';
// Native-only transport. The shared renderer never opens a localhost service
// or calls Photoshop directly. The existing host dispatcher owns each write.
(() => {
  const pending = new Map();
  // Numeric request ids restart after a renderer reload. Bind every message
  // to this document, including lifecycle events from the native host.
  const session = window.crypto.randomUUID();
  const allowed = new Set(['/v1/context', '/v1/view', '/v1/select', '/v1/preview', '/v1/upscale4k', '/v1/reuse']);
  let sequence = 0, lifecycle = null, shown = false, destroyed = false;
  function clear(reason) {
    for (const task of pending.values()) { clearTimeout(task.timer); task.reject(new Error(reason)); }
    pending.clear();
  }
  function rpc(path, data) {
    if (destroyed || !shown) return Promise.reject(new Error('属性窗已收起'));
    const id = String(++sequence);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        pending.delete(id);
        // A timed-out selection is never repeated automatically. Refresh reads
        // actual state; it cannot issue another layer write.
        reject(new Error('读取超时，请刷新确认实际方案；切换不会自动重试'));
      }, 8000);
      pending.set(id, { resolve, reject, timer });
      try { window.chrome.webview.postMessage({ id, session, path, data: data || {} }); }
      catch (error) { clearTimeout(timer); pending.delete(id); reject(error); }
    });
  }
  window.chrome.webview.addEventListener('message', event => {
    const value = event.data || {};
    if (value.session !== session) return;
    if (value.lifecycle === 'hide' || value.lifecycle === 'destroy') {
      shown = false; destroyed = value.lifecycle === 'destroy';
      if (lifecycle) lifecycle[destroyed ? 'destroy' : 'hide']();
      clear('属性窗已收起'); return;
    }
    if (value.lifecycle === 'show' && !destroyed && !shown) {
      shown = true; if (lifecycle) lifecycle.show(); return;
    }
    const task = pending.get(value.id);
    if (!task) return;
    clearTimeout(task.timer); pending.delete(value.id);
    if (value.ok) task.resolve(value.value);
    else task.reject(new Error(value.error || '属性操作失败'));
  });
  window.aiFillPropertiesPlatform = {
    readHealth: () => rpc('/v1/health', {}),
    request(path, data) {
      return allowed.has(path) ? rpc(path, data) : Promise.reject(new Error('不支持的属性操作'));
    },
    setup(value) { lifecycle = value; window.chrome.webview.postMessage({ path: 'ready', id: '', session, data: {} }); },
    resizeHeight(height) {
      if (destroyed || !shown) return;
      const h = Math.round(Number(height) || 0);
      if (h < 220 || h > 900) return;
      try { window.chrome.webview.postMessage({ path: 'resize', id: '', session, data: { height: h } }); } catch {}
    }
  };
  window.addEventListener('beforeunload', () => {
    destroyed = true; shown = false; if (lifecycle) lifecycle.destroy(); clear('属性窗已关闭');
  });
})();
