// The interface pictures of Season 9: DDS textures, decoded in the browser.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { decodeDds } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/seasonNinePictures.js')).href);

function dds(format, width, height, blocks) {
  const bytes = new Uint8Array(128 + blocks.length);
  const view = new DataView(bytes.buffer);
  view.setUint32(0, 0x20534444, true);
  view.setUint32(12, height, true);
  view.setUint32(16, width, true);
  bytes.set(new TextEncoder().encode(format), 84);
  bytes.set(blocks, 128);
  return bytes;
}

// Red and blue as the two colours; the first four pixels take one of the four colours each.
const COLOURS = [0x00, 0xf8, 0x1f, 0x00, 0b11100100, 0, 0, 0];
const pixel = (picture, x, y = 0) => [...picture.rgba.slice((y * picture.width + x) * 4, (y * picture.width + x) * 4 + 4)];

test('DXT3 has its own alpha for each pixel', () => {
  const picture = decodeDds(dds('DXT3', 4, 4, [0xf0, 0x08, 0, 0, 0, 0, 0, 0, ...COLOURS]));
  assert.deepEqual(pixel(picture, 0), [255, 0, 0, 0]);
  assert.deepEqual(pixel(picture, 1), [0, 0, 255, 255]);
  assert.deepEqual(pixel(picture, 2), [170, 0, 85, 136]);
  assert.deepEqual(pixel(picture, 3), [85, 0, 170, 0]);
});

test('DXT5 has steps between two alphas', () => {
  // The codes 0, 1, 2 and 7 for the first four pixels.
  const picture = decodeDds(dds('DXT5', 4, 4, [210, 0, 0b10001000, 0b1110, 0, 0, 0, 0, ...COLOURS]));
  assert.deepEqual([0, 1, 2, 3].map((x) => pixel(picture, x)[3]), [210, 0, 180, 30]);
});

test('DXT1 is opaque, or has a clear fourth colour', () => {
  assert.deepEqual(pixel(decodeDds(dds('DXT1', 4, 4, COLOURS)), 3), [85, 0, 170, 255]);
  const swapped = decodeDds(dds('DXT1', 4, 4, [0x1f, 0x00, 0x00, 0xf8, 0b11100100, 0, 0, 0]));
  assert.deepEqual(pixel(swapped, 2), [128, 0, 128, 255]);
  assert.equal(pixel(swapped, 3)[3], 0);
});

test('a picture whose sides are no multiple of four keeps its size', () => {
  const picture = decodeDds(dds('DXT1', 5, 2, [...COLOURS, 0x1f, 0x00, 0x00, 0x00, 0, 0, 0, 0]));
  assert.equal(picture.rgba.length, 5 * 2 * 4);
  assert.deepEqual(pixel(picture, 4), [0, 0, 255, 255]);
});

// A few thin lines of the interface are not packed: 32 bits for each pixel, where the masks say.
function plain(width, height, pixels, masks = [0xff0000, 0xff00, 0xff, 0xff000000], bits = 32) {
  const bytes = dds('\0\0\0\0', width, height, pixels);
  const view = new DataView(bytes.buffer);
  view.setUint32(80, 0x41, true);
  view.setUint32(88, bits, true);
  masks.forEach((mask, i) => view.setUint32(92 + i * 4, mask, true));
  return bytes;
}

test('a picture that is not packed is read by its masks', () => {
  const picture = decodeDds(plain(2, 1, [1, 2, 3, 4, 50, 60, 70, 255]));
  assert.deepEqual([pixel(picture, 0), pixel(picture, 1)], [[3, 2, 1, 4], [70, 60, 50, 255]]);
  const swapped = decodeDds(plain(1, 1, [1, 2, 3, 4], [0xff, 0xff00, 0xff0000, 0xff000000]));
  assert.deepEqual(pixel(swapped, 0), [1, 2, 3, 4]);
  assert.equal(decodeDds(plain(2, 1, [1, 2, 3, 4])), null);
  assert.equal(decodeDds(plain(1, 1, [1, 2, 3, 4], [0xf00, 0xf0, 0xf, 0xf000], 16)), null);
  assert.equal(decodeDds(plain(1, 1, [1, 2, 3, 4], [0x3ff, 0xff00, 0xff0000, 0xff000000])), null);
});

test('anything else is no picture', () => {
  assert.equal(decodeDds(new Uint8Array(10)), null);
  assert.equal(decodeDds(dds('DX10', 4, 4, COLOURS)), null);
  assert.equal(decodeDds(dds('DXT3', 64, 64, COLOURS)), null);
  assert.equal(decodeDds(dds('DXT1', 100000, 4, COLOURS)), null);
});
