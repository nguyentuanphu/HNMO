// Draws the pictures the admin panel's choosers show for monsters, NPCs, skills and maps, with the web game's own
// code, so a host sees what players see:
//   server/src/Web/Shared/wwwroot/img/game/monsters.webp   one 96x96 cell for each number (order: monsters.list)
//   server/src/Web/Shared/wwwroot/img/game/skills.webp     one 40x56 cell for each number (order: skills.list)
//   server/src/Web/Shared/wwwroot/img/game/map_<number>.webp   the game's own map picture
// Usage: node client/web/tools/make-admin-pictures.mjs [web game URL, default http://127.0.0.1:8081]
// Needs the web game's development bridge and `npm run build`; no game server. Only the data folder which every
// package has is read (/data), never Season 9's own pack; what that folder lacks has no picture.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import sharp from 'sharp';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const imageDir = path.join(repo, 'server/src/Web/Shared/wwwroot/img/game');
const listDir = path.join(repo, 'server/src/Web/Shared/Components/GamePictures');
const base = process.argv[2] ?? 'http://127.0.0.1:8081';
const COLUMNS = 24;
fs.mkdirSync(imageDir, { recursive: true });
fs.mkdirSync(listDir, { recursive: true });

const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined, args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--no-proxy-server'] });
const context = await browser.newContext({ serviceWorkers: 'block' });
const page = await context.newPage();
page.on('pageerror', (error) => console.log(`page: ${error.message}`));
await page.route('**/admin-pictures.html', (route) => route.fulfill({
  contentType: 'text/html',
  body: '<!doctype html><html><head><script type="importmap">{"imports":{"three":"/vendor/three/build/three.module.js","three/":"/vendor/three/"}}</script></head><body></body></html>',
}));
await page.goto(`${base}/admin-pictures.html`);

const dataUrl = (url) => Buffer.from(url.split(',')[1], 'base64');

/** Puts the pictures into one sheet and writes the numbers in the order of its cells. */
async function writeSheet(name, pictures, width, height) {
  const rows = Math.ceil(pictures.length / COLUMNS);
  const cells = await Promise.all(pictures.map(async (picture, index) => ({
    input: await sharp(picture.png).resize(width, height, { fit: 'contain', background: { r: 0, g: 0, b: 0, alpha: 0 } }).png().toBuffer(),
    left: (index % COLUMNS) * width, top: Math.floor(index / COLUMNS) * height,
  })));
  await sharp({ create: { width: COLUMNS * width, height: rows * height, channels: 4, background: { r: 0, g: 0, b: 0, alpha: 0 } } })
    .composite(cells).webp({ quality: 82, alphaQuality: 90, effort: 6 }).toFile(path.join(imageDir, `${name}.webp`));
  fs.writeFileSync(path.join(listDir, `${name}.list`), `${pictures.map((picture) => picture.number).join('\n')}\n`);
  console.log(`${name}: ${pictures.length} pictures`);
}

// Monsters and NPCs: drawn twice, first to find the figure in the picture, then filling the cell with it.
const numbers = await page.evaluate(async () => {
  const viewer = await import('/js/dev/monsterViewer.js');
  await viewer.ready();
  const { monsterCatalog } = await import('/js/game/monsterData.js');
  return [...monsterCatalog().byNumber.keys()].sort((a, b) => a - b);
});
await page.evaluate(async () => {
  const THREE = await import('three');
  const viewer = await import('/js/dev/monsterViewer.js');
  const { monsterCatalog } = await import('/js/game/monsterData.js');
  const SIZE = 256;
  const canvas = document.createElement('canvas');
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true, preserveDrawingBuffer: true });
  renderer.outputColorSpace = THREE.LinearSRGBColorSpace;
  renderer.setClearColor(0x000000, 0);
  renderer.setSize(SIZE, SIZE, false);
  const copy = document.createElement('canvas');
  copy.width = SIZE; copy.height = SIZE;
  const pen = copy.getContext('2d', { willReadFrequently: true });
  const wide = 3000;
  const light = new Float32Array(256 * 256 * 3).fill(1);
  window.drawMonster = async (number) => {
    const map = monsterCatalog().byNumber.get(number)?.maps?.[0] ?? null;
    const { row, character } = await viewer.auditOne(number, 0, map);
    if (!character || row.unknown || row.error || !row.visibleMeshes) { character?.release(); return null; }
    const world = { heights: new Float32Array(65536), light, flags: new Uint8Array(65536), mapNumber: map ?? 0 };
    const scene = new THREE.Scene();
    const root = new THREE.Group();
    root.rotation.x = -Math.PI / 2;
    scene.add(root);
    character.position.set(1000, 1000);
    character.cell = { x: 10, y: 10 };
    if (character.fixedAngle === null) character.angle = 0.45;
    character.update(0, world);
    character.update(0.3, world);
    root.add(character.group);
    const camera = new THREE.OrthographicCamera(-wide / 2, wide / 2, wide / 2, -wide / 2, 1, 20000);
    const center = new THREE.Vector3(1000, 300, -1000);
    camera.position.set(center.x, center.y + 1200, center.z + 6000);
    camera.lookAt(center);
    const draw = () => { renderer.render(scene, camera); pen.clearRect(0, 0, SIZE, SIZE); pen.drawImage(canvas, 0, 0); };
    const box = () => {
      const pixels = pen.getImageData(0, 0, SIZE, SIZE).data;
      let [left, top, right, bottom, count] = [SIZE, SIZE, -1, -1, 0];
      for (let y = 0; y < SIZE; y++) for (let x = 0; x < SIZE; x++) {
        if (pixels[(y * SIZE + x) * 4 + 3] < 40) continue;
        count++; left = Math.min(left, x); right = Math.max(right, x); top = Math.min(top, y); bottom = Math.max(bottom, y);
      }
      return { left, top, right, bottom, count };
    };
    let result = null;
    for (let pass = 0; pass < 3; pass++) {
      draw();
      const found = box();
      if (found.count < 4) break;
      if (pass === 2) { result = copy.toDataURL('image/png'); break; }
      const unit = (camera.right - camera.left) / SIZE;
      const x = camera.left + ((found.left + found.right + 1) / 2) * unit;
      const y = camera.top - ((found.top + found.bottom + 1) / 2) * unit;
      const half = (Math.max(found.right - found.left, found.bottom - found.top) + 3) * unit * 0.53;
      camera.left = x - half; camera.right = x + half; camera.top = y + half; camera.bottom = y - half;
      camera.updateProjectionMatrix();
    }
    character.release();
    return result;
  };
});
const monsters = [];
const without = [];
for (const number of numbers) {
  const png = await page.evaluate((n) => window.drawMonster(n).catch(() => null), number);
  if (png) monsters.push({ number, png: dataUrl(png) });
  else without.push(number);
}
await writeSheet('monsters', monsters, 96, 96);
if (without.length) console.log(`no picture for monster ${without.join(', ')}`);

// Skills: the cell of the game's own icon sheet.
const { out: skills, skipped } = await page.evaluate(async () => {
  const skillCode = await import('/js/game/skills.js');
  const list = await skillCode.loadSkillData();
  const folder = '/data/Interface/RmlUi/themes/legacy/';
  const cells = new Map();
  for (const file of ['skill_icons.rcss', 'master_skill_icons.rcss']) {
    const text = await (await fetch(folder + file)).text();
    for (const [, body] of text.matchAll(/@spritesheet\s+[\w-]+\s*\{([^}]*)\}/g)) {
      const src = /src:\s*"([^"]+)"/.exec(body)[1];
      for (const [, name, x, y, w, h] of body.matchAll(/([\w-]+):\s*(\d+)px\s+(\d+)px\s+(\d+)px\s+(\d+)px/g)) {
        cells.set(name, { url: new URL(src, location.origin + folder).pathname, x: +x, y: +y, w: +w, h: +h });
      }
    }
  }
  const images = new Map();
  const out = [];
  const skipped = [];
  const { NEW_SKILL_LOOKS } = await import('/js/game/newSkills.js');
  for (const key of Object.keys(list)) {
    const number = Number(key);
    // HNMO's own skills wear a game icon in another colour, as in the game.
    const look = NEW_SKILL_LOOKS[number];
    const cell = cells.get(skillCode.skillIconSprite(look?.icon.from ?? number, true));
    if (!cell || !list[number]?.name) continue;
    if (!images.has(cell.url)) {
      const image = new Image();
      image.src = cell.url;
      await image.decode();
      images.set(cell.url, image);
    }
    const canvas = document.createElement('canvas');
    canvas.width = cell.w; canvas.height = cell.h;
    const pen = canvas.getContext('2d');
    if (look) pen.filter = `hue-rotate(${look.icon.hue}deg) saturate(1.3)`;
    pen.drawImage(images.get(cell.url), cell.x, cell.y, cell.w, cell.h, 0, 0, cell.w, cell.h);
    // The game's sheet has empty cells (black) and cells which hold only a number: no picture for a host.
    const pixels = pen.getImageData(0, 0, cell.w, cell.h).data;
    const shades = new Map();
    for (let i = 0; i < pixels.length; i += 4) {
      const shade = (pixels[i] + pixels[i + 1] + pixels[i + 2]) >> 4;
      shades.set(shade, (shades.get(shade) ?? 0) + 1);
    }
    if (Math.max(...shades.values()) > cell.w * cell.h * 0.4) { skipped.push(number); continue; }
    out.push({ number, png: canvas.toDataURL('image/png') });
  }
  return { out, skipped };
});
console.log(`no picture for skill ${skipped.join(', ')}`);
await writeSheet('skills', skills.map((skill) => ({ number: skill.number, png: dataUrl(skill.png) })), 40, 56);

// Maps: the picture of the game's full-screen map, where the game has one.
const maps = await page.evaluate(async () => {
  const { loadMiniMapData } = await import('/js/game/miniMapData.js');
  const { loadImage } = await import('/js/ui/rml.js');
  const { filesFolder } = await import('/js/world.js');
  const out = [];
  for (let number = 0; number < 130; number++) {
    const data = await loadMiniMapData(number).catch(() => null);
    // Two worlds of the game keep the picture of the map before them; that would be the wrong map here.
    if (!data || !data.worldName || data.worldName !== `World${filesFolder(number)}`) continue;
    const picture = await loadImage(data.pictureUrl).catch(() => null);
    if (!picture) continue;
    const canvas = document.createElement('canvas');
    canvas.width = picture.width; canvas.height = picture.height;
    canvas.getContext('2d').drawImage(picture, 0, 0);
    out.push({ number, png: canvas.toDataURL('image/png') });
  }
  return out;
});
for (const map of maps) {
  await sharp(dataUrl(map.png)).resize(320, 320, { fit: 'inside' }).webp({ quality: 80, effort: 6 }).toFile(path.join(imageDir, `map_${map.number}.webp`));
}
fs.writeFileSync(path.join(listDir, 'maps.list'), `${maps.map((map) => map.number).join('\n')}\n`);
console.log(`maps: ${maps.map((map) => map.number).join(', ')}`);
await browser.close();
