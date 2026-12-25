import test from 'node:test';
import assert from 'node:assert/strict';
import { NodeBasisEncoder } from 'ktx2-encoder';
import { encodeTexture } from '../tools/convert-textures-ktx2.mjs';

const SIZE = 64;
const RGBA32 = 13; // the transcoder's plain format

/** The mean red value of each of the first levels. */
async function levelMeans(ktx2, levels) {
  const basis = await new NodeBasisEncoder().init();
  const file = new basis.KTX2File(new Uint8Array(ktx2));
  try {
    file.startTranscoding();
    return Array.from({ length: levels }, (_, level) => {
      const pixels = new Uint8Array(file.getImageTranscodedSizeInBytes(level, 0, 0, RGBA32));
      file.transcodeImage(pixels, level, 0, 0, RGBA32, 0, -1, -1);
      let sum = 0;
      for (let i = 0; i < pixels.length; i += 4) sum += pixels[i];
      return sum / (pixels.length / 4);
    });
  } finally {
    file.close();
    file.delete();
  }
}

// The desktop (and the original quality) averages the pixels as they are: black and white give the middle grey.
// Averaged as sRGB they give 188, and everything small or far away is too pale.
for (const isTga of [false, true]) {
  test(`the small copies of a ${isTga ? '.tga' : '.jpg'} are as bright as the picture`, async () => {
    const rgba = new Uint8Array(SIZE * SIZE * 4);
    for (let i = 0; i < SIZE * SIZE; i++) {
      const value = (i + Math.floor(i / SIZE)) % 2 ? 255 : 0;
      rgba.set([value, value, value, 255], i * 4);
    }
    const means = await levelMeans(await encodeTexture(rgba, SIZE, SIZE, isTga), 3);
    for (const mean of means) assert.ok(Math.abs(mean - 127.5) < 6, `means of the levels: ${means.join(', ')}`);
  });
}
