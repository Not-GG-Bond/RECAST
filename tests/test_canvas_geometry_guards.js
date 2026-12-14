'use strict';

// Execute the actual host-generated JavaScript geometry expressions with a tiny
// UnitValue mock. No Photoshop/COM session, document or API is accessed here.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const read = file => fs.readFileSync(path.join(__dirname, '../host/', file), 'utf8');
const fill = read('FillCapture.cs'), batch = read('BatchLayer.cs');

function verbatim(text, at) {
  const start = text.indexOf('@"', at);
  assert(start >= 0, 'production ExtendScript string exists');
  let result = '';
  for (let i = start + 2; i < text.length; i++) {
    if (text[i] !== '"') { result += text[i]; continue; }
    if (text[i + 1] === '"') { result += '"'; i++; continue; }
    return result;
  }
  throw new Error('unterminated production ExtendScript string');
}

function guard(text, method) {
  const at = text.indexOf(method);
  assert(at >= 0, 'production method exists: ' + method);
  const script = verbatim(text, at);
  const lines = script.split(/\r?\n/).filter(line => line.includes("doc.width.as('px')") && line.includes('docWidth') && line.includes('throw new Error'));
  assert.equal(lines.length, 1, 'one actual document-size rejection guard in ' + method);
  return lines[0].replace(/\bMETA\b/g, 'meta');
}

// GeometryMatches emits an ordinary C# concatenated string, rather than the
// verbatim scripts used by placement. Preserve every literal expression and
// substitute only the two metadata numbers that the C# caller serializes.
function geometryExpression(meta) {
  const at = fill.indexOf('public static bool GeometryMatches(');
  assert(at >= 0, 'production GeometryMatches exists');
  const start = fill.indexOf('Run(', at);
  assert(start >= 0, 'GeometryMatches sends an actual script');
  let quoted = false, escaped = false, depth = 0, token = '', pieces = [], ended = false;
  for (let i = start + 4; i < fill.length; i++) {
    const c = fill[i];
    if (quoted) {
      token += c;
      if (escaped) escaped = false;
      else if (c === '\\') escaped = true;
      else if (c === '"') quoted = false;
      continue;
    }
    if (c === '"') { quoted = true; token += c; continue; }
    if (c === '(') depth++;
    if (c === ')') { if (depth === 0) { pieces.push(token.trim()); ended = true; break; } depth--; }
    if (c === '+' && depth === 0) { pieces.push(token.trim()); token = ''; continue; }
    token += c;
  }
  assert(ended, 'GeometryMatches C# Run expression terminates');
  return pieces.map(piece => {
    if (piece.startsWith('"') && piece.endsWith('"')) return JSON.parse(piece);
    if (piece.includes('docWidth') || /^(width|w)$/.test(piece)) return String(meta.docWidth);
    if (piece.includes('docHeight') || /^(height|h)$/.test(piece)) return String(meta.docHeight);
    throw new Error('unrecognized GeometryMatches interpolation: ' + piece);
  }).join('');
}

const fixtures = [
  ['exact native pixels', 2520, 3352, true],
  ['width floating point roundoff', 2520.0000000000005, 3352, true],
  ['height floating point roundoff', 2520, 3352.0000000000005, true],
  ['roundoff on both axes', 2520.0000000000005, 3352.0000000000005, true],
  ['negative roundoff', 2519.9999999999995, 3351.9999999999995, true],
  ['small subpixel precision noise', 2520.005, 3352.005, true],
  ['one pixel wider', 2521, 3352, false],
  ['one pixel taller', 2520, 3353, false],
  ['one pixel narrower', 2519, 3352, false],
  ['one pixel shorter', 2520, 3351, false],
  ['beyond width tolerance', 2520.02, 3352, false],
  ['beyond height tolerance', 2520, 3352.02, false],
  ['NaN width', NaN, 3352, false],
  ['NaN height', 2520, NaN, false],
  ['positive infinite width', Infinity, 3352, false],
  ['positive infinite height', 2520, Infinity, false],
  ['negative infinite width', -Infinity, 3352, false],
  ['negative infinite height', 2520, -Infinity, false]
];

const checks = [
  ['FillCapture.GeometryMatches', null],
  ['FillCapture.Place', guard(fill, 'public static int Place(')],
  ['BatchLayer.ApplyShared', guard(batch, 'static async Task<int> ApplyShared(')],
  ['BatchLayer.ApplyLegacy', guard(batch, 'static int ApplyLegacy(')]
];
let passed = 0;
for (const [name, rejectionGuard] of checks) {
  for (const [label, width, height, expected] of fixtures) {
    const meta = { docWidth: 2520, docHeight: 3352 };
    let reads = 0;
    const unit = number => ({ as: unit => { assert.equal(unit, 'px'); reads++; return number; } });
    const doc = { width: unit(width), height: unit(height) };
    const app = { documents: [doc], activeDocument: doc };
    let result;
    if (rejectionGuard === null) result = Boolean(vm.runInNewContext('(function(){' + geometryExpression(meta) + '})()', { app }));
    else {
      try { result = vm.runInNewContext('(function(){' + rejectionGuard + '\nreturn true;})()', { doc, meta }); }
      catch (error) { assert.match(error.message, /画布尺寸/, name + ': only a geometry rejection is expected'); result = false; }
    }
    assert.ok(reads > 0, name + ': actual mocked UnitValue is inspected');
    assert.equal(result, expected, name + ': ' + label);
    passed++;
  }
  if (rejectionGuard !== null) {
    const invalidMetadata = [
      { docWidth: NaN, docHeight: 3352 }, { docWidth: Infinity, docHeight: 3352 },
      { docWidth: 2520, docHeight: NaN }, { docWidth: 2520, docHeight: Infinity },
      { docWidth: 0, docHeight: 3352 }, { docWidth: 2520 }
    ];
    const doc = { width: { as: () => 2520 }, height: { as: () => 3352 } };
    for (const meta of invalidMetadata) {
      assert.throws(() => vm.runInNewContext('(function(){' + rejectionGuard + '\nreturn true;})()', { doc, meta }), /画布尺寸/, name + ': invalid stored canvas dimensions must not skip validation');
      passed++;
    }
    assert.equal(vm.runInNewContext('(function(){' + rejectionGuard + '\nreturn true;})()', { doc, meta: {} }), true, name + ': legacy metadata without stored dimensions remains compatible');
    passed++;
  }
  console.log('PASS: ' + name + ' accepts floating point roundoff, rejects real size changes and nonfinite UnitValue pixels (' + fixtures.length + ' offline cases)');
}

const noDocument = vm.runInNewContext('(function(){' + geometryExpression({ docWidth: 2520, docHeight: 3352 }) + '})()', { app: { documents: [] } });
assert.equal(Boolean(noDocument), false, 'GeometryMatches still rejects a missing active document without reading its size');
passed++;
console.log('RESULT: ' + passed + ' source geometry checks passed; real Photoshop rendering and placement are not exercised.');
