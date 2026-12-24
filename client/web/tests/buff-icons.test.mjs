// The icons of the effect strip: three pictures of 80 tiles each, the named icons of HNMO's own effects (180 to 188), and
// every tile the strip asks for exists in its sheets.
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import sharp from 'sharp';

const { iconDecorator } = await import('../public/js/ui/buffStrip.js');
const { buffDefinition, buffStripOrder, loadBuffData } = await import('../public/js/game/buffs.js');
const data = new URL('../../src/bin/Data/', import.meta.url);
const buffsText = readFileSync(new URL('Buffs/Buffs.json', data), 'utf8').replace(/^\uFEFF/, '');
const { buffs } = JSON.parse(buffsText);

const realFetch = globalThis.fetch;
globalThis.fetch = async () => new Response(buffsText);
await loadBuffData();
globalThis.fetch = realFetch;

/** The effects of HNMO's own skills (the server's MagicEffectNumber). */
const HNMO_EFFECTS = [180, 181, 182, 183, 184, 185, 186, 187, 188];

/** The sprites of the stylesheets buff_strip.rml links, as a look has them: name to picture and place. */
function stripSprites(theme) {
  const rml = readFileSync(new URL('Interface/RmlUi/buff_strip.rml', data), 'utf8');
  const sprites = new Map();
  for (const [, href] of rml.matchAll(/<link type="text\/rcss" href="([^"]+)"/g)) {
    const file = new URL(`Interface/RmlUi/themes/${theme}/${href}`, data);
    if (!existsSync(file)) continue;
    for (const [, body] of readFileSync(file, 'utf8').matchAll(/@spritesheet\s+[\w-]+\s*\{([^}]*)\}/g)) {
      const src = new URL(/src:\s*"([^"]+)"/.exec(body)[1], file);
      for (const [, name, x, y, w, h] of body.matchAll(/([\w-]+):\s*(\d+)px (\d+)px (\d+)px (\d+)px;/g)) {
        sprites.set(name, { src, left: Number(x), top: Number(y), width: Number(w), height: Number(h) });
      }
    }
  }
  return sprites;
}

/** The mean colourfulness (largest minus smallest channel) of a sprite; an empty cell is black or a grey number. */
async function colourfulness({ src, left, top, width, height }) {
  // The .jpg a stylesheet names is an .OZJ file: a JPEG behind a 24-byte header.
  const folder = new URL('./', src);
  const name = decodeURIComponent(src.pathname.split('/').pop()).replace(/\.jpg$/i, '.ozj').toLowerCase();
  const file = readdirSync(folder).find((entry) => entry.toLowerCase() === name);
  assert.ok(file, `${name} exists`);
  const bytes = readFileSync(new URL(file, folder));
  const { data: pixels, info } = await sharp(bytes.subarray(24)).extract({ left, top, width, height }).raw().toBuffer({ resolveWithObject: true });
  let sum = 0;
  for (let i = 0; i < pixels.length; i += info.channels) {
    sum += Math.max(pixels[i], pixels[i + 1], pixels[i + 2]) - Math.min(pixels[i], pixels[i + 1], pixels[i + 2]);
  }
  return sum / (width * height);
}

test("an effect's icon lies in one of three pictures of 80 tiles", () => {
  assert.equal(iconDecorator(1), 'image(atlas1-0)');
  assert.equal(iconDecorator(80), 'image(atlas1-79)');
  assert.equal(iconDecorator(81), 'image(atlas2-0)');
  assert.equal(iconDecorator(160), 'image(atlas2-79)');
  assert.equal(iconDecorator(161), 'image(atlas3-0)');
  assert.equal(iconDecorator(169), 'image(atlas3-8)');
});

test('both looks have the tile of every shown effect, and the game master effect is not shown', () => {
  assert.equal(buffs.find((buff) => buff.number === 28).hidden, true);
  for (const theme of ['legacy', 'modern']) {
    const sprites = stripSprites(theme);
    for (const buff of buffs.filter((entry) => !entry.hidden)) {
      const tile = iconDecorator(buff.number).slice('image('.length, -1);
      assert.ok(sprites.has(tile), `${theme}: ${tile} of ${buff.name}`);
    }
  }
});

test("HNMO's own effects are on the strip, the curse on the bad side, each with a picture of its own", async () => {
  assert.deepEqual(HNMO_EFFECTS.filter((number) => !buffDefinition(number)), []);
  assert.deepEqual(HNMO_EFFECTS.filter((number) => buffDefinition(number).kind === 'debuff'), [186]);
  assert.deepEqual(buffStripOrder(HNMO_EFFECTS).toSorted((a, b) => a - b), HNMO_EFFECTS);
  assert.equal(buffStripOrder(HNMO_EFFECTS).at(-1), 186);
  // Iron Defense (187) has the icon of the game's own Iron Defense effect (134), which the server doesn't send.
  assert.equal(iconDecorator(187), iconDecorator(134));
  const others = new Set(buffs.filter((buff) => !HNMO_EFFECTS.includes(buff.number) && buff.number !== 134).map((buff) => iconDecorator(buff.number)));
  const own = HNMO_EFFECTS.map(iconDecorator);
  assert.equal(new Set(own).size, own.length);
  for (const icon of own) assert.ok(!others.has(icon), `${icon} is no other effect's`);
  for (const theme of ['legacy', 'modern']) {
    const sprites = stripSprites(theme);
    for (const number of HNMO_EFFECTS) {
      const sprite = sprites.get(iconDecorator(number).slice('image('.length, -1));
      assert.ok(await colourfulness(sprite) > 20, `${theme}: the cell of ${number} has a picture`);
    }
  }
  // The measure does tell an empty cell (the third picture has only the number 180 in effect 180's cell).
  assert.ok(await colourfulness(stripSprites('legacy').get('atlas3-19')) < 5);
});
