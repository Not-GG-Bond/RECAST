'use strict';
// Framework-free controller: an in-flight reply is tied to both the layer and
// request generation, so a late reply cannot restore a previous layer's view.
class PropertiesController {
  constructor({ context, request, render }) { this.context = context; this.request = request; this.render = render; this.revision = 0; this.selecting = false; this.key = ''; this.signature = ''; this.retryPending = false; this.selectionError = null; }
  static key(c) { return c ? [c.docId, c.layerId, c.selectedCount, c.fileReference, c.parentPath, c.historyId, c.docName, c.docWidth, c.docHeight, c.compID == null ? '' : c.compID].join('|') : ''; }
  static layerKey(c) { return c ? [c.docId, c.layerId, c.selectedCount, c.fileReference].join('|') : ''; }
  invalidate() { this.revision++; this.key = ''; this.signature = ''; }
  async refresh() {
    if (this.selecting) return;
    const revision = ++this.revision;
    try {
      const context = await this.context({ passive: true }); if (revision !== this.revision) return;
      // A passive read yielded to ongoing input. Keep the previous preview;
      // clicking a result still performs fresh context and host validation.
      if (context && context.contextDeferred) { this.retryPending = true; return; }
      this.retryPending = !!(context && context.contextPending);
      if (this.retryPending) {
        // A temporary host/modal lock is not an empty document. Keep the
        // current preview and retry from the existing health timer.
        this.show(this.view && this.view.matched ? { ...this.view, canSelect: false, hint: '正在等待 PS 就绪…' } : { matched: false, hint: '正在等待 PS 就绪…' });
        return;
      }
      if (context && context.busyBatch) {
        const view = await this.request('/v1/view', { generation: true });
        if (revision === this.revision) { this.retryPending = !!view.contextPending; this.show(view); }
        return;
      }
      const key = PropertiesController.key(context);
      if (this.selectionError && this.selectionError.key !== key) this.selectionError = null;
      if (this.key !== key) {
        this.key = key;
        // A different comp is still the same result layer. Keep its preview
        // while verifying the fresh view, but do not allow stale selection.
        const sameLayer = this.view && this.view.matched && PropertiesController.layerKey(this.view.context) === PropertiesController.layerKey(context);
        this.show(sameLayer ? { ...this.view, canSelect: false, hint: '正在读取所选图层…' } : { matched: false, hint: '正在读取所选图层…' });
      }
      if (!context || context.selectedCount !== 1 || !context.fileReference) { this.show({ matched: false, hint: '选择一个 RECAST 生成图层查看方案' }); return; }
      const view = await this.request('/v1/view', { context });
      if (revision !== this.revision) return;
      this.retryPending = !!view.contextPending;
      this.show(view);
    } catch (error) { if (revision === this.revision) this.show({ matched: false, disconnected: true, hint: error.message || 'RECAST 正在准备，请稍候…' }); }
  }
  show(view) { if (this.selectionError && view.matched && PropertiesController.key(view.context) === this.selectionError.key) view = { ...view, error: this.selectionError.message }; const signature = JSON.stringify(view); if (signature !== this.signature) { this.signature = signature; this.render(view); } this.view = view; }
  async select(id, unprotected=false) {
    if (this.selecting || !this.view || !this.view.matched || !this.view.canSelect) return;
    const view = this.view, item = view.items.find(v => v.id === id); if (!item || item.pending || item.unavailable) return;
    this.selecting = true; const revision = ++this.revision; this.show({ ...view, selecting: true });
    try {
      const current = await this.context({ passive: false });
      if (revision !== this.revision || PropertiesController.key(current) !== PropertiesController.key(view.context)) return;
      const next = await this.request('/v1/select', { context: view.context, resultId: id, ...(unprotected?{unprotected:true}:{}) });
      if (revision === this.revision) { this.selectionError = null; this.key = PropertiesController.key(next.context); this.show(next); }
    } catch (error) { if (revision === this.revision) { this.selectionError = { key: PropertiesController.key(view.context), message: error.message || '方案切换失败，请重试' }; this.show(view); } }
    finally {
      this.selecting = false;
      if (this.view && this.view.selecting) this.show({ ...this.view, selecting: false, canSelect: revision === this.revision && this.view.canSelect });
      await this.refresh();
    }
  }
}
if (typeof module !== 'undefined') module.exports = PropertiesController;

if (typeof window !== 'undefined') window.AIFillPropertiesController = PropertiesController;
