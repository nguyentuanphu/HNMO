#!/usr/bin/env node
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads';
import { fileURLToPath, pathToFileURL } from 'node:url';

const OZJ_PREFIX_BYTES = 24;
const OZT_PREFIX_BYTES = 4;
const SKIP_TOP_FOLDERS = new Set(['interface', 'local', 'logo', 'ingameshopscript', 'fonts']);
// Terrain tiles and minimap textures (World*/mini_map.ozt|.tga loaded directly without KTX2 fallback) must stay unconverted.
const NON_KTX2_WORLD_ASSET_RE = /^world\d+\/(?:tile|exttile|terrain|mini_map(?:\.|$))/i;
const TEXTURE_EXT_RE = /\.(ozj|ozt|jpe?g|tga)$/i;

export function shouldConvert(relPath) {
  const normalized = relPath.replace(/\\/g, '/').replace(/^\/+/, '');
  if (!TEXTURE_EXT_RE.test(normalized)) return false;
  const slash = normalized.indexOf('/');
  if (slash > 0 && SKIP_TOP_FOLDERS.has(normalized.slice(0, slash).toLowerCase())) {
    return false;
  }
  if (NON_KTX2_WORLD_ASSET_RE.test(normalized)) {
    return false;
  }
  return true;
}

/**
 * The files to convert, one per name. A .jpg and a .tga of one name are two different pictures (Lorencia's tree stumps
 * and bushes, tree_01) and would both become <name>.ktx2, so neither is converted: the game loads the files themselves.
 */
export function convertibleFiles(relPaths) {
  const byStem = new Map();
  for (const rel of relPaths) {
    if (!shouldConvert(rel)) continue;
    const ext = path.extname(rel);
    const stem = rel.slice(0, -ext.length).toLowerCase();
    const isTga = /^\.(?:ozt|tga)$/i.test(ext);
    const known = byStem.get(stem);
    if (!known) byStem.set(stem, { rel, isTga, shared: false });
    else if (known.isTga !== isTga) known.shared = true;
  }
  return [...byStem.values()].filter((file) => !file.shared).map((file) => file.rel);
}

let encoder = null;

/** Encodes one picture, with its small copies (mipmaps), as KTX2: UASTC for a .tga (with alpha), ETC1S for a .jpg. */
export async function encodeTexture(rgba, width, height, isTga) {
  if (!encoder) {
    const { NodeBasisEncoder } = await import('ktx2-encoder');
    // The library has no option for it: the small copies are averaged from the pixels as they are, like the desktop's.
    // Basis averages them as sRGB by default, which makes everything small or far away too pale.
    class PlainMipmapEncoder extends NodeBasisEncoder {
      async init() {
        const basis = await super.init();
        return {
          ...basis,
          BasisEncoder: function BasisEncoder() {
            const basisEncoder = new basis.BasisEncoder();
            basisEncoder.setMipSRGB(false);
            return basisEncoder;
          },
        };
      }
    }
    encoder = new PlainMipmapEncoder();
  }
  return encoder.encode(rgba, {
    imageDecoder: async () => ({ data: rgba, width, height }),
    isUASTC: isTga,
    needSupercompression: isTga,
    enableRDO: isTga,
    qualityLevel: isTga ? undefined : 200,
    compressionLevel: isTga ? undefined : 2,
    generateMipmap: true,
    isSetKTX2SRGBTransferFunc: false,
    isYFlip: false,
  });
}

function isDirectCliExecution() {
  if (!process.argv[1]) return false;
  try {
    return fs.realpathSync(process.argv[1]) === fs.realpathSync(fileURLToPath(import.meta.url));
  } catch {
    return path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));
  }
}

if (!isMainThread) {
  const { dataDir, jobs, formatsUrl } = workerData;
  const { default: sharp } = await import('sharp');
  const { decodeTGA } = await import(formatsUrl);

  const results = [];
  for (const relPath of jobs) {
    const fullPath = path.join(dataDir, relPath);
    const ext = path.extname(relPath).toLowerCase();
    const isTga = ext === '.ozt' || ext === '.tga';
    try {
      const raw = fs.readFileSync(fullPath);
      let rgba;
      let width;
      let height;

      if (isTga) {
        const payload = ext === '.ozt' ? raw.subarray(OZT_PREFIX_BYTES) : raw;
        const decoded = decodeTGA(new Uint8Array(payload.buffer, payload.byteOffset, payload.byteLength));
        rgba = decoded.pixels;
        width = decoded.width;
        height = decoded.height;
      } else {
        const payload = ext === '.ozj' ? raw.subarray(OZJ_PREFIX_BYTES) : raw;
        const { data, info } = await sharp(payload).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
        rgba = new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
        width = info.width;
        height = info.height;
      }

      if (width < 4 || height < 4) {
        results.push({ relPath, ok: false, reason: 'too-small' });
        continue;
      }

      const ktx2Bytes = await encodeTexture(rgba, width, height, isTga);

      const outRel = relPath.slice(0, -ext.length) + '.ktx2';
      const outFull = path.join(dataDir, outRel);
      fs.writeFileSync(outFull, ktx2Bytes);
      results.push({
        relPath,
        outRel,
        ok: true,
        srcBytes: raw.length,
        ktxBytes: ktx2Bytes.length,
      });
    } catch (err) {
      results.push({ relPath, ok: false, reason: err instanceof Error ? err.message : String(err) });
    }
  }
  parentPort.postMessage(results);
} else if (isDirectCliExecution()) {
  const args = process.argv.slice(2);
  if (args.length < 2) {
    console.error('Usage: node convert-textures-ktx2.mjs <dataDir> <allowlistFile>');
    process.exit(1);
  }

  const dataDir = path.resolve(args[0]);
  const allowlistFile = path.resolve(args[1]);
  const webDir = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
  const formatsUrl = pathToFileURL(path.join(webDir, 'public', 'js', 'formats.js')).href;

  const lines = fs.readFileSync(allowlistFile, 'utf8')
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0 && !line.startsWith('#'));

  const jobs = convertibleFiles(lines.filter((rel) => fs.existsSync(path.join(dataDir, rel))));

  const workerCount = Math.min(Math.max(1, os.cpus().length), Math.max(1, jobs.length));
  const buckets = Array.from({ length: workerCount }, () => []);
  jobs.forEach((job, idx) => buckets[idx % workerCount].push(job));

  const t0 = performance.now();
  const allResults = (await Promise.all(buckets.map((bucket) => new Promise((resolve, reject) => {
    const worker = new Worker(new URL(import.meta.url), {
      workerData: { dataDir, jobs: bucket, formatsUrl },
    });
    worker.on('message', resolve);
    worker.on('error', reject);
  })))).flat();

  let converted = 0;
  let failed = 0;
  let srcTotal = 0;
  let ktxTotal = 0;
  const added = [];
  for (const res of allResults) {
    if (res.ok) {
      converted++;
      srcTotal += res.srcBytes;
      ktxTotal += res.ktxBytes;
      added.push(res.outRel);
    } else {
      failed++;
    }
  }

  if (added.length > 0) {
    fs.appendFileSync(allowlistFile, added.join('\n') + '\n', 'utf8');
  }

  const secs = ((performance.now() - t0) / 1000).toFixed(1);
  console.log(
    `KTX2: converted ${converted}/${jobs.length} textures (${failed} skipped/kept original) in ${secs}s: `
    + `${(srcTotal / (1024 * 1024)).toFixed(2)} MB -> ${(ktxTotal / (1024 * 1024)).toFixed(2)} MB`,
  );
}
