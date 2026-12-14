'use strict';
// Parse inertly, then copy through a DOM allowlist. Raw HTML and remote images
// never become active document content.
(() => {
  const md = window.markdownit({ html: false, linkify: false, typographer: false, breaks: true });
  const allowed = new Set(['P', 'BR', 'STRONG', 'EM', 'S', 'CODE', 'PRE', 'UL', 'OL', 'LI', 'BLOCKQUOTE', 'H1', 'H2', 'H3', 'H4', 'H5', 'H6', 'HR', 'TABLE', 'THEAD', 'TBODY', 'TR', 'TH', 'TD', 'A']);
  function copyNode(node) {
    if (node.nodeType === Node.TEXT_NODE) return document.createTextNode(node.textContent);
    if (node.nodeType !== Node.ELEMENT_NODE) return document.createTextNode('');
    if (!allowed.has(node.tagName)) return document.createTextNode(node.tagName === 'IMG' ? (node.getAttribute('alt') || '图片') : node.textContent);
    const el = document.createElement(node.tagName.toLowerCase());
    if (node.tagName === 'A') {
      try { const url = new URL(node.getAttribute('href')); if (['https:', 'http:'].includes(url.protocol)) { el.href = url.href; el.title = url.href; } } catch {}
    }
    if (node.tagName === 'OL' && /^\d{1,6}$/.test(node.getAttribute('start') || '')) el.setAttribute('start', node.getAttribute('start'));
    if (node.tagName === 'CODE' && node.parentElement?.tagName === 'PRE' && (!node.className || /\blanguage-(text|txt|plaintext|prompt)\b/i.test(node.className))) el.dataset.prompt = 'true';
    for (const child of node.childNodes) el.append(copyNode(child));
    return el;
  }
  window.renderChatMarkdown = (element, text, copyCode) => {
    const parsed = new DOMParser().parseFromString(md.render(text), 'text/html');
    element.replaceChildren(...Array.from(parsed.body.childNodes).filter(n => n.nodeType !== Node.TEXT_NODE || n.textContent.trim()).map(copyNode));
    for (const table of element.querySelectorAll('table')) { const wrap = document.createElement('div'); wrap.className = 'table-scroll'; table.replaceWith(wrap); wrap.append(table); }
    for (const block of element.querySelectorAll('pre')) {
      const code = block.querySelector('code'), button = document.createElement('button');
      block.classList.toggle('prompt-code', !code || code.dataset.prompt === 'true');
      button.className = 'copy-code'; button.title = '复制代码'; button.setAttribute('aria-label', '复制代码');
      const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); icon.setAttribute('viewBox', '0 0 24 24'); icon.setAttribute('aria-hidden', 'true'); icon.setAttribute('fill', 'none'); icon.setAttribute('stroke', 'currentColor'); icon.setAttribute('stroke-width', '1.5');
      const path = document.createElementNS('http://www.w3.org/2000/svg', 'path'); path.setAttribute('d', 'M9 8V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-3M5 8h8a3 3 0 0 1 3 3v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V10a2 2 0 0 1 2-2Z'); icon.append(path); button.append(icon);
      button.onclick = () => copyCode(code ? code.textContent : block.textContent); block.append(button);
    }
  };
})();
