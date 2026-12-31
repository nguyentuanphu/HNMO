// Makes the Season 9 data pack of a packaged HNMO folder from the repository's Season 9 data.
import fs from 'node:fs';
import path from 'node:path';

export interface AssembleSeasonDataInput {
  base: string;
  delta: string;
  sameList: string[];
  full: string;
}

export interface AssembleSeasonDataResult {
  fromBase: number;
  fromDelta: number;
}

function walk(root: string, relative = ''): string[] {
  const files: string[] = [];
  for (const entry of fs.readdirSync(path.join(root, relative), { withFileTypes: true })) {
    const rel = relative ? `${relative}/${entry.name}` : entry.name;
    if (entry.isDirectory()) files.push(...walk(root, rel));
    else if (entry.isFile()) files.push(rel);
  }
  return files;
}

export function readSameList(text: string): string[] {
  return text.split(/\r?\n/).map((line) => line.trim()).filter((line) => line.length > 0 && !line.startsWith('#'));
}

export function assembleSeasonData({
  base,
  delta,
  sameList,
  full,
}: AssembleSeasonDataInput): AssembleSeasonDataResult {
  const baseByLower = new Map(walk(base).map((rel) => [rel.toLowerCase(), rel]));
  const missing: string[] = [];
  let fromBase = 0;

  for (const rel of sameList) {
    const source = baseByLower.get(rel.toLowerCase());
    if (!source) {
      missing.push(rel);
      continue;
    }
    fs.mkdirSync(path.dirname(path.join(full, rel)), { recursive: true });
    fs.copyFileSync(path.join(base, source), path.join(full, rel));
    fromBase += 1;
  }

  if (missing.length > 0) {
    throw new Error(
      `${missing.length} listed Season 9 file(s) are not in the base game Data, e.g. ${missing.slice(0, 5).join(', ')}`,
    );
  }

  let fromDelta = 0;
  for (const rel of walk(delta)) {
    fs.mkdirSync(path.dirname(path.join(full, rel)), { recursive: true });
    fs.copyFileSync(path.join(delta, rel), path.join(full, rel));
    fromDelta += 1;
  }

  return { fromBase, fromDelta };
}
