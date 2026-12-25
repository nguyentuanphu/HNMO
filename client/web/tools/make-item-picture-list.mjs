/**
 * Writes the list of the item pictures which exist and where the drawing stands inside each of them. The pictures have
 * wide empty edges, so the admin panel cuts them off to show the items big enough.
 *
 *   node tools/make-item-picture-list.mjs
 *
 * One line per item: group number width height left top right bottom
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const folder = path.join(root, 'server/src/Web/ItemEditor/wwwroot/img/items');
const list = path.join(root, 'server/src/Web/Shared/Components/GamePictures/items.list');

const items = fs.readdirSync(folder)
  .map((file) => /^item_(\d+)_(\d+)_0\.png$/.exec(file))
  .filter(Boolean)
  .map((match) => ({ file: match[0], group: Number(match[1]), number: Number(match[2]) }))
  .sort((a, b) => a.group - b.group || a.number - b.number);

const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined });
const page = await browser.newPage();
const lines = [];
for (let start = 0; start < items.length; start += 100) {
  const part = items.slice(start, start + 100);
  const boxes = await page.evaluate(async (sources) => Promise.all(sources.map(async (source) => {
    const image = new Image();
    image.src = `data:image/png;base64,${source}`;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = image.width;
    canvas.height = image.height;
    const context = canvas.getContext('2d', { willReadFrequently: true });
    context.drawImage(image, 0, 0);
    const { data } = context.getImageData(0, 0, image.width, image.height);
    let [left, top, right, bottom] = [image.width, image.height, 0, 0];
    for (let y = 0; y < image.height; y += 1) {
      for (let x = 0; x < image.width; x += 1) {
        if (data[(y * image.width + x) * 4 + 3] > 24) {
          left = Math.min(left, x); top = Math.min(top, y); right = Math.max(right, x + 1); bottom = Math.max(bottom, y + 1);
        }
      }
    }

    return right > left ? [image.width, image.height, left, top, right, bottom] : null;
  })), part.map((item) => fs.readFileSync(path.join(folder, item.file)).toString('base64')));
  boxes.forEach((box, index) => {
    if (box) {
      lines.push([part[index].group, part[index].number, ...box].join(' '));
    } else {
      console.log(`empty picture: ${part[index].file}`);
    }
  });
}

await browser.close();
fs.writeFileSync(list, `${lines.join('\n')}\n`);
console.log(`${lines.length} item pictures`);
