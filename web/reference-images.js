'use strict';
// Reference photos keep their own aspect ratio and never inherit the selection size.
async function prepareReference(file) {
  const missingType = file && (!file.type || file.type === 'application/octet-stream');
  if (!file || (!['image/png', 'image/jpeg', 'image/webp'].includes(file.type) && !(missingType && /\.(png|jpe?g|webp)$/i.test(file.name || '')))) throw new Error('参考图支持 PNG、JPEG 或 WebP。');
  if (file.size > 30 * 1024 * 1024) throw new Error('原始参考图不能超过 30 MB。');
  const data = await new Promise((resolve, reject) => {
    const reader = new FileReader(); reader.onload = () => resolve(reader.result); reader.onerror = () => reject(new Error('无法读取参考图。')); reader.readAsDataURL(file);
  });
  // Windows clipboard/file drops may have no MIME type. The extension was
  // validated above; preserve that supported route before shared decoding.
  const type = /\.png$/i.test(file.name) ? 'image/png' : /\.webp$/i.test(file.name) ? 'image/webp' : 'image/jpeg';
  return prepareReferenceData({ name: file.name, dataUrl: missingType ? data.replace(/^data:[^;]*;base64,/i, 'data:' + type + ';base64,') : data });
}
// Canvas snapshots follow the exact same decode, colour space and size rules
// as uploaded references. A native data URL is not trusted without decoding.
async function prepareReferenceData(snapshot) {
  if (!snapshot || typeof snapshot.dataUrl !== 'string' || !/^data:image\/(png|jpeg|webp);base64,/i.test(snapshot.dataUrl)) throw new Error('参考图数据无效。');
  const data = snapshot.dataUrl;
  const image = await new Promise((resolve, reject) => {
    const img = new Image(); img.onload = () => resolve(img); img.onerror = () => reject(new Error('参考图无法解码，请换一张图片。')); img.src = data;
  });
  const w = image.naturalWidth, h = image.naturalHeight;
  if (!w || !h || w * h > 64e6) throw new Error('参考图最多支持 6400 万像素。');
  const scale = Math.min(1, 4096 / Math.max(w, h)), canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(w * scale)); canvas.height = Math.max(1, Math.round(h * scale));
  const ctx = canvas.getContext('2d', { colorSpace: 'srgb' });
  if (!ctx) throw new Error('无法处理参考图。');
  ctx.imageSmoothingEnabled = true; ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(image, 0, 0, canvas.width, canvas.height);
  let dataUrl = canvas.toDataURL('image/png');
  const byteSize = url => Math.floor((url.length - url.indexOf(',') - 1) * 3 / 4);
  if (byteSize(dataUrl) > 12 * 1024 * 1024) {
    // Flatten transparency on white only when the lossless image exceeds the cap.
    ctx.globalCompositeOperation = 'destination-over'; ctx.fillStyle = '#ffffff'; ctx.fillRect(0, 0, canvas.width, canvas.height);
    dataUrl = canvas.toDataURL('image/jpeg', 0.94);
  }
  if (byteSize(dataUrl) > 12 * 1024 * 1024) throw new Error('处理后的参考图超过 12 MB，请裁剪后添加。');
  return { name: String(snapshot.name || '当前画面.png').slice(0, 260), dataUrl, role: 'auto', note: '', bytes: byteSize(dataUrl), width: canvas.width, height: canvas.height };
}
