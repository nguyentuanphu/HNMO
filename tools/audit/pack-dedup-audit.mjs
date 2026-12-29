#!/usr/bin/env node
// PACK-DEDUP-110: Deterministic duplicate-payload analyzer for HNMO Server & Client build outputs.
// Scans target directories for byte-identical files (DLLs, fonts, shared textures/data, licenses),
// computes exact reclaimable MB, and proposes safe 1.1.0 hardlink / shared-folder layout.
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

export function classifyPath(relPath) {
  const p = relPath.toLowerCase().replaceAll('\\', '/');
  const base = path.basename(p);
  if (
    base.endsWith('.dll') ||
    base.endsWith('.so') ||
    base.endsWith('.dylib') ||
    base === 'coreclr.dll' ||
    base === 'hostfxr.dll' ||
    base === 'clrjit.dll'
  ) {
    return 'dotnet-runtime';
  }
  if (
    p.includes('/fonts/') ||
    base.endsWith('.ttf') ||
    base.endsWith('.otf') ||
    base.endsWith('.woff') ||
    base.endsWith('.woff2') ||
    base.endsWith('.hpk') ||
    base.endsWith('.png') ||
    base.endsWith('.webp') ||
    base.endsWith('.ktx2') ||
    base.endsWith('.ogg')
  ) {
    return 'assets-fonts';
  }
  if (p.includes('/_framework/') || p.includes('/_content/') || base.endsWith('.js') || base.endsWith('.css') || base.endsWith('.wasm')) {
    return 'web-static';
  }
  if (p.includes('license') || base === 'ofl.txt' || base.startsWith('notice')) {
    return 'licenses';
  }
  return 'other';
}

function hashFileSync(filePath) {
  const hash = createHash('sha256');
  const buf = fs.readFileSync(filePath);
  hash.update(buf);
  return { sha256: hash.digest('hex'), size: buf.length };
}

function walkFiles(dir, label, rootDir, out = []) {
  if (!fs.existsSync(dir)) return out;
  const entries = fs.readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name));
  for (const entry of entries) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, label, rootDir, out);
    } else if (entry.isFile()) {
      const rel = `${label}/${path.relative(rootDir, full).replaceAll('\\', '/')}`;
      out.push({ fullPath: full, relPath: rel });
    }
  }
  return out;
}

export function analyzePackDuplicates(targets) {
  const normalizedTargets = targets.map((t) =>
    typeof t === 'string'
      ? { label: path.basename(path.resolve(t)), dir: path.resolve(t) }
      : { label: t.label, dir: path.resolve(t.dir) },
  );
  normalizedTargets.sort((a, b) => a.label.localeCompare(b.label));

  const allFiles = [];
  for (const target of normalizedTargets) {
    walkFiles(target.dir, target.label, target.dir, allFiles);
  }
  allFiles.sort((a, b) => a.relPath.localeCompare(b.relPath));

  const byHash = new Map();
  let totalBytes = 0;

  for (const file of allFiles) {
    const { sha256, size } = hashFileSync(file.fullPath);
    totalBytes += size;
    const existing = byHash.get(sha256);
    if (existing) {
      existing.paths.push(file.relPath);
    } else {
      byHash.set(sha256, {
        sha256,
        size,
        category: classifyPath(file.relPath),
        paths: [file.relPath],
      });
    }
  }

  const duplicateGroups = [];
  const categoryReclaimable = {
    'dotnet-runtime': 0,
    'assets-fonts': 0,
    'web-static': 0,
    licenses: 0,
    other: 0,
  };
  let reclaimableBytes = 0;
  let duplicateFileCopies = 0;

  for (const group of byHash.values()) {
    if (group.paths.length > 1 && group.size > 0) {
      const extraCopies = group.paths.length - 1;
      const saved = extraCopies * group.size;
      reclaimableBytes += saved;
      duplicateFileCopies += extraCopies;
      categoryReclaimable[group.category] = (categoryReclaimable[group.category] ?? 0) + saved;
      duplicateGroups.push({
        sha256: group.sha256,
        category: group.category,
        sizeBytes: group.size,
        reclaimableBytes: saved,
        count: group.paths.length,
        paths: group.paths,
      });
    }
  }

  duplicateGroups.sort((a, b) => b.reclaimableBytes - a.reclaimableBytes || a.sha256.localeCompare(b.sha256));

  const toMB = (bytes) => Number((bytes / (1024 * 1024)).toFixed(2));
  const categoryReclaimableMB = Object.fromEntries(
    Object.entries(categoryReclaimable).map(([k, v]) => [k, toMB(v)]),
  );

  return {
    scannedFiles: allFiles.length,
    uniqueFiles: byHash.size,
    duplicateFileCopies,
    totalBytes,
    totalMB: toMB(totalBytes),
    reclaimableBytes,
    reclaimableMB: toMB(reclaimableBytes),
    categoryReclaimableBytes: categoryReclaimable,
    categoryReclaimableMB,
    proposedLayout110: {
      sharedDotnetRuntime: 'runtime/dotnet/ (DOTNET_ROOT + DOTNET_MULTILEVEL_LOOKUP=0)',
      sharedAssets: 'shared/assets/ (hardlink or single Data/packs + fonts mount)',
      consolidatedLicenses: 'licenses/THIRD-PARTY-LICENSES.txt (single merged notice file)',
    },
    topDuplicates: duplicateGroups.slice(0, 25),
  };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const args = process.argv.slice(2);
  const dirs = [];
  let failAboveMb = null;
  for (let i = 0; i < args.length; i += 1) {
    if (args[i] === '--dir' && args[i + 1]) dirs.push(args[++i]);
    else if (args[i] === '--fail-above-mb' && args[i + 1]) failAboveMb = Number(args[++i]);
  }
  if (dirs.length === 0) {
    console.error('Usage: pack-dedup-audit.mjs --dir <path> [--dir <path2> ...] [--fail-above-mb <N>]');
    process.exit(2);
  }
  const report = analyzePackDuplicates(dirs);
  console.log(JSON.stringify(report, null, 2));
  if (failAboveMb !== null && Number.isFinite(failAboveMb) && report.reclaimableMB > failAboveMb) {
    process.exit(1);
  }
}
