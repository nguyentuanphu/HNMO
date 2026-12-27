import test from 'node:test';
import assert from 'node:assert/strict';
import { buildVietQrPayload, encodeQrMatrix } from '../public/js/vietqr.js';
import { readQrMatrix } from './qr-reader.mjs';

const input = { bin: '970436', account: '0123456789', accountName: 'Nguyễn Văn A', amount: 50000, message: 'HNMO12345' };

test('a phone reads the code of a bank transfer', () => {
  const payload = buildVietQrPayload(input);
  const read = readQrMatrix(encodeQrMatrix(payload));
  assert.equal(read.text, payload);
  assert.equal(read.level, 'M');
});

test('every size of the code can be read, also one which is filled to the last byte', () => {
  const versions = new Set();
  for (let length = 1; length <= 213; length++) {
    const text = Array.from({ length }, (_, i) => String.fromCharCode(33 + ((i * 7 + length) % 90))).join('');
    const read = readQrMatrix(encodeQrMatrix(text));
    assert.equal(read.text, text, `${length} bytes`);
    versions.add(read.version);
  }

  assert.deepEqual([...versions], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
});

test('a text which is too long gives no code with a part of it', () => {
  assert.throws(() => encodeQrMatrix('x'.repeat(214)), RangeError);
});
