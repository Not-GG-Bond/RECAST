'use strict';
const assert = require('assert');
const { sourceCrop } = require('../web/image-geometry');
const p = { width: 1200, height: 600, paddedWidth: 1200, paddedHeight: 800, left: 0, top: 100 };
assert.deepStrictEqual(sourceCrop(p, 1536, 1024), { left: 0, top: 128, width: 1536, height: 768 });
const ignored = sourceCrop(p, 1024, 1024);
assert.deepStrictEqual(ignored, { left: 0, top: 128, width: 1024, height: 768 });
// A landmark at normalized input coords must stay at the same document coords,
// even when the returned frame's aspect differs from the requested aspect.
for (const [x, y] of [[0, 0], [400, 250], [1200, 600]]) {
  const apiX = (x + p.left) / p.paddedWidth * 1024, apiY = (y + p.top) / p.paddedHeight * 1024;
  assert(Math.abs((apiX - ignored.left) / ignored.width * p.width - x) < 1e-8);
  assert(Math.abs((apiY - ignored.top) / ignored.height * p.height - y) < 1e-8);
}
assert(ignored.left >= 0 && ignored.left + ignored.width <= 1024 && ignored.top + ignored.height <= 1024);
console.log('PASS: exact inverse input mapping preserves landmarks without a second center crop');
