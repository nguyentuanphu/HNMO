import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const mobileRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const require = createRequire(import.meta.url);

function loadSharp() {
  const candidates = [
    path.join(mobileRoot, 'node_modules', 'sharp'),
    path.resolve(mobileRoot, '..', 'client', 'web', 'node_modules', 'sharp'),
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      return require(candidate);
    }
  }
  return require('sharp');
}

const ASSETS = [
  {
    src: path.join(mobileRoot, 'resources', 'icon.svg'),
    dest: path.join(mobileRoot, 'public', 'images', 'icon-192.png'),
    size: 192,
  },
  {
    src: path.join(mobileRoot, 'resources', 'icon.svg'),
    dest: path.join(mobileRoot, 'public', 'images', 'icon-512.png'),
    size: 512,
  },
  {
    src: path.join(mobileRoot, 'resources', 'icon.svg'),
    dest: path.join(mobileRoot, 'resources', 'icon.png'),
    size: 1024,
  },
  {
    src: path.join(mobileRoot, 'resources', 'splash.svg'),
    dest: path.join(mobileRoot, 'resources', 'splash.png'),
    size: 2732,
  },
];

async function generateAssets() {
  const checkOnly = process.argv.includes('--check');
  const sharp = loadSharp();

  for (const asset of ASSETS) {
    if (!fs.existsSync(asset.src)) {
      throw new Error(`Missing vector asset source: ${asset.src}`);
    }
    if (checkOnly) {
      if (!fs.existsSync(asset.dest)) {
        throw new Error(`Missing generated asset ${asset.dest}. Run: npm run generate:assets`);
      }
      continue;
    }
    fs.mkdirSync(path.dirname(asset.dest), { recursive: true });
    await sharp(asset.src, { density: 300 })
      .resize(asset.size, asset.size, { fit: 'cover' })
      .png({ compressionLevel: 9 })
      .toFile(asset.dest);
  }

  console.log(
    checkOnly
      ? 'Mobile generated PNG assets verified.'
      : `Generated ${ASSETS.length} PNG assets from resources/*.svg.`,
  );
}

await generateAssets();
