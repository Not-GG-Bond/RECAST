'use strict';
const assert = require('node:assert/strict');
const context = require('../web/selection-context.js');

const image = { naturalWidth: 286, naturalHeight: 307, width: 2048, height: 2048 };
assert.deepEqual(context.sourceSize(image), { width: 286, height: 307 }, 'native capture dimensions take precedence over the 2K generation canvas');
assert.deepEqual(context.outputSize(286, 307), { width: 715, height: 768 }, 'small context image is enlarged proportionally without changing source geometry');
assert.deepEqual(context.outputSize(2048, 2048), { width: 1536, height: 1536 }, 'large context image is reduced to the model-safe limit');
assert.throws(() => context.sourceSize({ naturalWidth: 0, naturalHeight: 307 }), /dimensions/);
assert.throws(() => context.outputSize(286, 307, 1536, 768), /size/);
console.log('PASS: local-selection context uses native capture dimensions, not 2K output dimensions, and scales only its context copy');
