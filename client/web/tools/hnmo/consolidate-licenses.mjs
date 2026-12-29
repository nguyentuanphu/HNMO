#!/usr/bin/env node
// PACK-DEDUP-110: Consolidates loose font/library license and notice files into a single THIRD-PARTY-LICENSES.txt
// while preserving every upstream copyright and license text verbatim.
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

export const OUTPUT_FILENAME = 'THIRD-PARTY-LICENSES.txt';

export function isLicenseFileName(name) {
  const n = name.toLowerCase();
  if (n === OUTPUT_FILENAME.toLowerCase()) return false;
  return (
    n === 'ofl.txt' ||
    n.startsWith('license') ||
    n.startsWith('notice') ||
    n.endsWith('-license') ||
    n.endsWith('-license.txt') ||
    n.endsWith('-notice') ||
    n.endsWith('-notice.txt')
  );
}

function walkSorted(dir, rootDir, out = []) {
  if (!fs.existsSync(dir)) return out;
  const entries = fs.readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name));
  for (const entry of entries) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkSorted(full, rootDir, out);
    } else if (entry.isFile() && isLicenseFileName(entry.name)) {
      const rel = path.relative(rootDir, full).replaceAll('\\', '/');
      out.push({ fullPath: full, relPath: rel });
    }
  }
  return out;
}

export function consolidateLicenses({ inDirs, outFile, prune = false }) {
  const dirs = Array.isArray(inDirs) ? inDirs : [inDirs];
  const collected = [];
  for (const dir of dirs) {
    walkSorted(path.resolve(dir), path.resolve(dir), collected);
  }
  collected.sort((a, b) => a.relPath.localeCompare(b.relPath));

  // Group byte-identical notices while preserving every distinct notice verbatim and listing all covered paths.
  const byHash = new Map();
  for (const item of collected) {
    const raw = fs.readFileSync(item.fullPath, 'utf8').replace(/\r\n/g, '\n').trimEnd();
    const sha = createHash('sha256').update(raw, 'utf8').digest('hex');
    const existing = byHash.get(sha);
    if (existing) {
      existing.paths.push(item.relPath);
    } else {
      byHash.set(sha, { sha, paths: [item.relPath], text: raw });
    }
  }

  const sections = [];
  sections.push('HNMO Third-Party Licenses & Notices');
  sections.push('All upstream copyright notices and license texts are preserved verbatim below.');
  sections.push('');

  for (const group of byHash.values()) {
    sections.push('================================================================================');
    sections.push(`Component(s): ${group.paths.join(', ')}`);
    sections.push('================================================================================');
    sections.push('');
    sections.push(group.text);
    sections.push('');
  }

  const resolvedOut = path.resolve(outFile);
  fs.mkdirSync(path.dirname(resolvedOut), { recursive: true });
  fs.writeFileSync(resolvedOut, sections.join('\n'), 'utf8');

  let prunedCount = 0;
  if (prune) {
    for (const item of collected) {
      if (path.resolve(item.fullPath) !== resolvedOut && fs.existsSync(item.fullPath)) {
        fs.unlinkSync(item.fullPath);
        prunedCount += 1;
      }
    }
    // Remove empty subdirectories left behind after pruning.
    for (const dir of dirs) {
      removeEmptyDirs(path.resolve(dir), path.resolve(dir));
    }
  }

  return {
    sourceCount: collected.length,
    uniqueNoticeCount: byHash.size,
    prunedCount,
    outFile: resolvedOut,
    paths: collected.map((c) => c.relPath),
  };
}

function removeEmptyDirs(dir, rootDir) {
  if (!fs.existsSync(dir)) return;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      removeEmptyDirs(path.join(dir, entry.name), rootDir);
    }
  }
  if (dir !== rootDir && fs.readdirSync(dir).length === 0) {
    fs.rmdirSync(dir);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const args = process.argv.slice(2);
  const inDirs = [];
  let outFile = '';
  let prune = false;
  for (let i = 0; i < args.length; i += 1) {
    if (args[i] === '--in-dir' && args[i + 1]) inDirs.push(args[++i]);
    else if (args[i] === '--out-file' && args[i + 1]) outFile = args[++i];
    else if (args[i] === '--prune') prune = true;
  }
  if (inDirs.length === 0 || !outFile) {
    console.error('Usage: consolidate-licenses.mjs --in-dir <dir> [--in-dir <dir2>] --out-file <path> [--prune]');
    process.exit(2);
  }
  const result = consolidateLicenses({ inDirs, outFile, prune });
  console.log(JSON.stringify(result, null, 2));
}
