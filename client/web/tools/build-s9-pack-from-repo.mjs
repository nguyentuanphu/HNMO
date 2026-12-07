#!/usr/bin/env node
// Makes the Season 9 data pack of a packaged HNMO folder from the repository's Season 9 data.
//
//   node client/web/tools/build-s9-pack-from-repo.mjs <base game Data> <Data_S9> <same-as-Data list> <pack folder>
//        [--base-allowlist <file>] [--keep-full <folder>]
//
// client/src/bin/Data_S9 holds only the Season 9 files that are new or differ from client/src/bin/Data;
// client/src/bin/Data_S9.same-as-Data.txt names the Season 9 files that are byte for byte the base game's.
// Together they are the full Season 9 Data: this tool lays that out in a temporary folder (base files first,
// Data_S9 over them) and hands it to build-s9-pack.mjs, so the pack is what that tool makes from the full
// Season 9 Data: the world's looks and sounds only, plus the base files a packaged folder's allowlist leaves out.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildSeasonPack, formatSummary } from './build-s9-pack.mjs';

/** Relative paths of every file below root, with / separators. */
function walk(root, relative = '') {
  const files = [];
  for (const entry of fs.readdirSync(path.join(root, relative), { withFileTypes: true })) {
    const rel = relative ? `${relative}/${entry.name}` : entry.name;
    if (entry.isDirectory()) files.push(...walk(root, rel));
    else if (entry.isFile()) files.push(rel);
  }
  return files;
}

/** Reads the same-as-Data list: one relative path per line, # comments and blank lines ignored. */
export function readSameList(text) {
  return text.split(/\r?\n/).map((line) => line.trim()).filter((line) => line && !line.startsWith('#'));
}

/**
 * Lays out the full Season 9 Data in `full`: every listed file copied from the base game (found ignoring case,
 * written under the list's spelling), then every Data_S9 file over it. Returns the counts; throws when a listed
 * file is missing from the base game, since the pack would then lack it without anyone noticing.
 */
export function assembleSeasonData({ base, delta, sameList, full }) {
  const baseByLower = new Map(walk(base).map((rel) => [rel.toLowerCase(), rel]));
  const missing = [];
  let fromBase = 0;
  for (const rel of sameList) {
    const source = baseByLower.get(rel.toLowerCase());
    if (!source) { missing.push(rel); continue; }
    fs.mkdirSync(path.dirname(path.join(full, rel)), { recursive: true });
    fs.copyFileSync(path.join(base, source), path.join(full, rel));
    fromBase += 1;
  }
  if (missing.length) {
    throw new Error(`${missing.length} listed Season 9 file(s) are not in the base game Data, e.g. ${missing.slice(0, 5).join(', ')}`);
  }
  let fromDelta = 0;
  for (const rel of walk(delta)) {
    fs.mkdirSync(path.dirname(path.join(full, rel)), { recursive: true });
    fs.copyFileSync(path.join(delta, rel), path.join(full, rel));
    fromDelta += 1;
  }
  return { fromBase, fromDelta };
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const option = (name) => {
    const at = args.indexOf(name);
    if (at < 0) return null;
    const value = args[at + 1];
    args.splice(at, 2);
    return value ?? '';
  };
  const allowlistPath = option('--base-allowlist');
  const keepFull = option('--keep-full');
  const [base, delta, listPath, out] = args;
  if (!base || !delta || !listPath || !out || allowlistPath === '' || keepFull === '') {
    console.error('Usage: node build-s9-pack-from-repo.mjs <base game Data> <Data_S9> <same-as-Data list> <pack folder> [--base-allowlist <file>] [--keep-full <folder>]');
    process.exit(2);
  }
  if (fs.existsSync(out) && fs.readdirSync(out).length > 0) {
    console.error(`${out} isn't empty: pick a new folder (an old pack's files would stay in it).`);
    process.exit(2);
  }
  const baseAllowlist = allowlistPath
    ? fs.readFileSync(allowlistPath, 'utf8').split(/\r?\n/).map((line) => line.trim()).filter(Boolean)
    : null;
  const full = keepFull ?? fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-s9-full-'));
  try {
    const { fromBase, fromDelta } = assembleSeasonData({
      base, delta, sameList: readSameList(fs.readFileSync(listPath, 'utf8')), full,
    });
    console.log(`Season 9 Data laid out: ${fromBase} files from the base game, ${fromDelta} from ${delta}`);
    console.log(formatSummary(buildSeasonPack({ season: full, base, out, baseAllowlist })));
  } finally {
    if (!keepFull) fs.rmSync(full, { recursive: true, force: true });
  }
}
