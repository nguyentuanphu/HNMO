// The pictures of the Season 9 interface (Interface/GFx/*.ozd, which the bridge serves at /data/s9/Interface/GFx):
// decrypted like the models of that season, then a DDS texture. Each one is read once and kept as an address for CSS.

import { decryptModulusPayload } from '../modulusCipher.js';
import { SeasonNineFrame, type FrameArt } from './seasonNineFrame.js';

export interface DecodedPicture { width: number; height: number; rgba: Uint8ClampedArray }

const DDS_MAGIC = 0x20534444;
const DDS_HEADER = 128;
const MAX_SIDE = 4096;

function color565(value: number): [number, number, number] {
  const r = value >> 11, g = (value >> 5) & 0x3f, b = value & 0x1f;
  return [(r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2)];
}

const BYTE_MASKS = [0xff, 0xff00, 0xff0000, 0xff000000];

/** The pixels of a texture that is not packed, 32 bits each with a whole byte per colour; null for any other kind. */
function decodePlain(bytes: Uint8Array, view: DataView, width: number, height: number): DecodedPicture | null {
  const places = [92, 96, 100, 104].map((at) => BYTE_MASKS.indexOf(view.getUint32(at, true)));
  const plain = view.getUint32(84, true) === 0 && view.getUint32(88, true) === 32;
  if (!plain || places.includes(-1) || bytes.length < DDS_HEADER + width * height * 4) return null;
  const rgba = new Uint8ClampedArray(width * height * 4);
  for (let i = 0; i < rgba.length; i++) rgba[i] = bytes[DDS_HEADER + (i & ~3) + places[i & 3]!]!;
  return { width, height, rgba };
}

/** Decodes the first image of a DXT1, DXT3, DXT5 or plain 32-bit texture; null for anything else or a file cut short. */
export function decodeDds(bytes: Uint8Array): DecodedPicture | null {
  if (bytes.length < DDS_HEADER) return null;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (view.getUint32(0, true) !== DDS_MAGIC) return null;
  const height = view.getUint32(12, true), width = view.getUint32(16, true);
  const format = ['DXT1', 'DXT3', 'DXT5'].indexOf(String.fromCharCode(...bytes.subarray(84, 88)));
  if (width < 1 || height < 1 || width > MAX_SIDE || height > MAX_SIDE) return null;
  if (format < 0) return decodePlain(bytes, view, width, height);
  const blockSize = format === 0 ? 8 : 16;
  const columns = Math.ceil(width / 4), rows = Math.ceil(height / 4);
  if (bytes.length < DDS_HEADER + columns * rows * blockSize) return null;

  const rgba = new Uint8ClampedArray(width * height * 4);
  const alpha = new Uint8Array(16);
  for (let block = 0; block < columns * rows; block++) {
    let at = DDS_HEADER + block * blockSize;
    alpha.fill(255);
    if (format === 1) {
      for (let i = 0; i < 16; i++) alpha[i] = ((bytes[at + (i >> 1)]! >> ((i & 1) * 4)) & 15) * 17;
      at += 8;
    } else if (format === 2) {
      const a0 = bytes[at]!, a1 = bytes[at + 1]!;
      for (let i = 0; i < 16; i++) {
        const bit = i * 3, byte = at + 2 + (bit >> 3);
        const code = ((bytes[byte]! | ((bit >> 3) < 5 ? bytes[byte + 1]! << 8 : 0)) >> (bit & 7)) & 7;
        if (code === 0) alpha[i] = a0;
        else if (code === 1) alpha[i] = a1;
        else if (a0 > a1) alpha[i] = ((8 - code) * a0 + (code - 1) * a1) / 7;
        else alpha[i] = code === 6 ? 0 : code === 7 ? 255 : ((6 - code) * a0 + (code - 1) * a1) / 5;
      }
      at += 8;
    }

    const c0 = view.getUint16(at, true), c1 = view.getUint16(at + 2, true), codes = view.getUint32(at + 4, true);
    const first = color565(c0), second = color565(c1);
    const threeColours = format === 0 && c0 <= c1;
    const mix = (a: number, b: number): number[] => first.map((value, i) => (value * a + second[i]! * b) / (a + b));
    const palette = [first, second, threeColours ? mix(1, 1) : mix(2, 1), threeColours ? [0, 0, 0] : mix(1, 2)];
    const left = (block % columns) * 4, top = Math.floor(block / columns) * 4;
    for (let i = 0; i < 16; i++) {
      const x = left + (i & 3), y = top + (i >> 2);
      if (x >= width || y >= height) continue;
      const code = (codes >>> (i * 2)) & 3, to = (y * width + x) * 4, colour = palette[code]!;
      rgba[to] = colour[0]!;
      rgba[to + 1] = colour[1]!;
      rgba[to + 2] = colour[2]!;
      rgba[to + 3] = threeColours && code === 3 ? 0 : alpha[i]!;
    }
  }

  return { width, height, rgba };
}

/** Keeps what `load` gives per key; a failed one is asked for again next time. */
function once<T>(load: (key: string) => Promise<T>): (key: string) => Promise<T> {
  const kept = new Map<string, Promise<T>>();
  return (key) => {
    let value = kept.get(key);
    if (!value) {
      value = load(key);
      kept.set(key, value);
      value.catch(() => { kept.delete(key); });
    }

    return value;
  };
}

async function blobUrl(canvas: HTMLCanvasElement, name: string): Promise<string> {
  const blob = await new Promise<Blob | null>((resolve) => { canvas.toBlob(resolve); });
  if (!blob) throw new Error(`${name}: no picture`);
  return URL.createObjectURL(blob);
}

/** A picture's pixels, by its name without the ending. */
export const seasonNineCanvas = once(async (name: string): Promise<HTMLCanvasElement> => {
  const answer = await fetch(`/data/s9/Interface/GFx/${name}.ozd`);
  if (!answer.ok) throw new Error(`${name}: ${answer.status}`);
  const picture = decodeDds(decryptModulusPayload(new Uint8Array(await answer.arrayBuffer())));
  if (!picture) throw new Error(`${name}: not a picture`);
  const canvas = document.createElement('canvas');
  canvas.width = picture.width;
  canvas.height = picture.height;
  canvas.getContext('2d', { willReadFrequently: true })!.putImageData(new ImageData(picture.rgba, picture.width, picture.height), 0, 0);
  return canvas;
});

/** The address of a picture, by its name without the ending. */
export const seasonNinePicture = once(async (name: string): Promise<string> => blobUrl(await seasonNineCanvas(name), name));

/** A frame of the interface, by its name without the ending. */
export const seasonNineFrame = once(async (name: string): Promise<SeasonNineFrame> => {
  const answer = await fetch(`/data/s9/Interface/GFx/${name}.ozg`);
  if (!answer.ok) throw new Error(`${name}: ${answer.status}`);
  return new SeasonNineFrame(decryptModulusPayload(new Uint8Array(await answer.arrayBuffer())));
});

/** The part of a picture one bitmap of a frame draws, and how many of its pixels one unit of the frame has. */
export interface PicturePart { url: string; scaleX: number; scaleY: number }

const parts = once(async (key: string): Promise<PicturePart> => {
  const [name = '', ...numbers] = key.split('|');
  const [wholeWidth = 1, wholeHeight = 1, x = 0, y = 0, width = 1, height = 1] = numbers.map(Number);
  const picture = await seasonNineCanvas(name);
  const scaleX = picture.width / wholeWidth, scaleY = picture.height / wholeHeight;
  if (x === 0 && y === 0 && width === wholeWidth && height === wholeHeight) return { url: await seasonNinePicture(name), scaleX, scaleY };
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(width * scaleX));
  canvas.height = Math.max(1, Math.round(height * scaleY));
  canvas.getContext('2d', { willReadFrequently: true })!
    .drawImage(picture, x * scaleX, y * scaleY, width * scaleX, height * scaleY, 0, 0, canvas.width, canvas.height);
  return { url: await blobUrl(canvas, name), scaleX, scaleY };
});

/** Cuts one bitmap of a frame out of its picture: a frame may name parts of one large picture. */
export const seasonNinePart = (art: FrameArt): Promise<PicturePart> => (
  parts([art.picture, art.pictureWidth, art.pictureHeight, art.x, art.y, art.width, art.height].join('|')));

/** Gives an element a picture as its background, stretched to the element: the files are scaled to powers of two. */
export function setPicture(element: HTMLElement, name: string): void {
  element.dataset.picture = name;
  element.style.backgroundSize = '100% 100%';
  seasonNinePicture(name).then((url) => {
    if (element.dataset.picture === name) element.style.backgroundImage = `url("${url}")`;
  }).catch((error: unknown) => { console.warn('Interface', error); });
}
