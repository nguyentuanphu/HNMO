// Reads the squares of a QR code as ISO/IEC 18004 describes it, for the tests. It corrects nothing: a code with any wrong square is refused.

/** For each version: codewords for correction per block and the number of blocks of the level M; the places of the small squares. */
const LEVEL_M = [[10, 1], [16, 1], [26, 1], [18, 2], [24, 2], [16, 4], [18, 4], [22, 4], [22, 5], [26, 5]];
const TOTAL_CODEWORDS = [26, 44, 70, 100, 134, 172, 196, 242, 292, 346];
const ALIGNMENT = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];
const MASKS = [
  (r, c) => (r + c) % 2, r => r % 2, (r, c) => c % 3, (r, c) => (r + c) % 3,
  (r, c) => (Math.floor(r / 2) + Math.floor(c / 3)) % 2, (r, c) => ((r * c) % 2) + ((r * c) % 3),
  (r, c) => (((r * c) % 2) + ((r * c) % 3)) % 2, (r, c) => (((r + c) % 2) + ((r * c) % 3)) % 2,
];

const checkBits = (value, count, polynomial) => {
  let rest = value << count;
  for (let bit = 31 - Math.clz32(rest); rest >= 1 << count; bit = 31 - Math.clz32(rest)) rest ^= polynomial << (bit - count);
  return (value << count) | rest;
};

function multiply(a, b) {
  let product = 0;
  for (let i = 7; i >= 0; i--) product = (product << 1) ^ ((product >> 7) * 0x11d) ^ (((b >> i) & 1) * a);
  return product;
}

export function readQrMatrix(modules) {
  const size = modules.length;
  const version = (size - 17) / 4;
  const number = places => places.reduce((sum, [r, c], i) => sum | (modules[r][c] << i), 0);
  const fail = reason => { throw new Error(`QR code of version ${version}: ${reason}`); };
  const fixed = Array.from({ length: size }, () => new Array(size).fill(false));

  // Finder squares with their white border, timing lines and small squares.
  const expect = (r, c, dark) => {
    if (modules[r]?.[c] === undefined) return;
    fixed[r][c] = true;
    if (modules[r][c] !== (dark ? 1 : 0)) fail(`square ${r},${c} of a pattern is wrong`);
  };
  for (const [top, left] of [[0, 0], [0, size - 7], [size - 7, 0]]) {
    for (let r = -1; r <= 7; r++) {
      for (let c = -1; c <= 7; c++) {
        const ring = Math.max(Math.abs(r - 3), Math.abs(c - 3));
        expect(top + r, left + c, ring !== 2 && ring !== 4);
      }
    }
  }
  for (let i = 8; i < size - 8; i++) {
    expect(6, i, i % 2 === 0);
    expect(i, 6, i % 2 === 0);
  }
  const places = ALIGNMENT[version - 1];
  for (const row of places) {
    for (const column of places) {
      if ((row === 6 && column === 6) || (row === 6 && column === size - 7) || (row === size - 7 && column === 6)) continue;
      for (let r = -2; r <= 2; r++) for (let c = -2; c <= 2; c++) expect(row + r, column + c, Math.max(Math.abs(r), Math.abs(c)) !== 1);
    }
  }
  expect(size - 8, 8, true);

  // Format: level and mask, written twice.
  const first = [[0, 8], [1, 8], [2, 8], [3, 8], [4, 8], [5, 8], [7, 8], [8, 8], [8, 7], [8, 5], [8, 4], [8, 3], [8, 2], [8, 1], [8, 0]];
  const second = Array.from({ length: 15 }, (_, i) => (i < 8 ? [8, size - 1 - i] : [size - 15 + i, 8]));
  for (const [r, c] of [...first, ...second]) fixed[r][c] = true;
  const format = number(first) ^ 0x5412;
  if (number(second) !== number(first)) fail('the two copies of the format differ');
  if (checkBits(format >> 10, 10, 0x537) !== format) fail('the format is damaged');
  const level = ['M', 'L', 'H', 'Q'][format >> 13];
  if (level !== 'M') fail(`level ${level} isn't expected`);
  const mask = MASKS[(format >> 10) & 7];

  if (version >= 7) {
    const near = Array.from({ length: 18 }, (_, i) => [Math.floor(i / 3), size - 11 + (i % 3)]);
    const far = near.map(([r, c]) => [c, r]);
    for (const [r, c] of [...near, ...far]) fixed[r][c] = true;
    if (number(near) !== checkBits(version, 12, 0x1f25) || number(far) !== number(near)) fail('the version is wrong');
  }

  // Codewords, from the bottom right in pairs of columns.
  const bits = [];
  for (let right = size - 1, up = true; right > 0; right -= 2, up = !up) {
    if (right === 6) right = 5;
    for (let step = 0; step < size; step++) {
      const r = up ? size - 1 - step : step;
      for (const c of [right, right - 1]) if (!fixed[r][c]) bits.push(modules[r][c] ^ (mask(r, c) === 0 ? 1 : 0));
    }
  }
  const byteAt = (list, at) => list.slice(at, at + 8).reduce((sum, bit) => (sum << 1) | bit, 0);
  const total = TOTAL_CODEWORDS[version - 1];
  if (bits.length < total * 8 || bits.length > (total * 8) + 7) fail(`${bits.length} squares for ${total} codewords`);
  const codewords = Array.from({ length: total }, (_, i) => byteAt(bits, i * 8));

  // Blocks: the longer ones are the last.
  const [correction, count] = LEVEL_M[version - 1];
  const dataLength = total - (correction * count);
  const short = Math.floor(dataLength / count);
  const longer = dataLength % count;
  const blocks = Array.from({ length: count }, () => []);
  let next = 0;
  for (let i = 0; i <= short; i++) blocks.forEach((block, b) => { if (i < short || b >= count - longer) block.push(codewords[next++]); });
  const data = blocks.flat();
  for (let i = 0; i < correction; i++) blocks.forEach(block => block.push(codewords[next++]));
  for (const block of blocks) {
    for (let i = 0, root = 1; i < correction; i++, root = multiply(root, 2)) {
      if (block.reduce((sum, codeword) => multiply(sum, root) ^ codeword, 0) !== 0) fail('a block is damaged');
    }
  }

  const text = data.flatMap(byte => Array.from({ length: 8 }, (_, i) => (byte >> (7 - i)) & 1));
  if (((text[0] << 3) | (text[1] << 2) | (text[2] << 1) | text[3]) !== 4) fail('not written as bytes');
  const lengthBits = version <= 9 ? 8 : 16;
  const length = text.slice(4, 4 + lengthBits).reduce((sum, bit) => (sum << 1) | bit, 0);
  const bytes = Uint8Array.from({ length }, (_, i) => byteAt(text, 4 + lengthBits + (i * 8)));
  return { version, level, text: new TextDecoder().decode(bytes) };
}
