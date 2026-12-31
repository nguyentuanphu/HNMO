// Prepares a Season 9 data pack for an HNMO folder (strict TypeScript).
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

export const SEASON_FOLDER = /^(World\d+|Object\d+|Monster|Item|Skill|Effect|Player|NPC|Sound|Music)$/i;
// The Season 9 windows of the web game: frames (.ozg), their pictures (.ozd), and NaviMap minimaps (.ozp),
// which the bridge serves on routes of their own (S9InterfaceAssetEndpoint). Without them a Season 9 world
// shows Season 6.3 windows or 404s on Season 9 NaviMap pictures.
export const SEASON_INTERFACE_FILE = /^Interface\/GFx\/(?:[^/]+\.(ozg|ozd)|NaviMap\/[^/]+\.ozp)$/i;

export function isServedFromPack(rel: string): boolean {
  const slash = rel.indexOf('/');
  return (slash > 0 && SEASON_FOLDER.test(rel.slice(0, slash))) || SEASON_INTERFACE_FILE.test(rel);
}
export const FOLDER_NOTES = /^(thumbs\.db|desktop\.ini|descript\.ion|\.ds_store)$|\.(psd|attbak|bak|tmp|xcf|pdn|orig)$/i;

const FOLDER_NAMES = ['Monster', 'Item', 'Skill', 'Effect', 'Player', 'NPC', 'Sound', 'Music'];

export interface FolderPackStats {
  taken: number;
  takenBytes: number;
  same: number;
  outside: number;
}

export interface BuildSeasonPackOptions {
  season: string;
  base: string;
  out: string;
  dryRun?: boolean;
  baseAllowlist?: Iterable<string> | null;
}

export interface SeasonPackSummary {
  folders: Record<string, FolderPackStats>;
  taken: number;
  takenBytes: number;
  same: number;
  notShipped: number;
  outside: number;
  outsideFolders: string[];
}

function canonicalFolder(top: string): string {
  if (/^world\d+$/i.test(top)) return 'WorldN';
  if (/^object\d+$/i.test(top)) return 'ObjectN';
  return FOLDER_NAMES.find((name) => name.toLowerCase() === top.toLowerCase()) ?? top;
}

function walk(root: string, relative = ''): string[] {
  const files: string[] = [];
  const folder = path.join(root, relative);
  for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
    const rel = relative ? `${relative}/${entry.name}` : entry.name;
    if (entry.isDirectory()) files.push(...walk(root, rel));
    else if (entry.isFile() && !FOLDER_NOTES.test(entry.name)) files.push(rel);
  }
  return files;
}

function indexIgnoringCase(root: string): Map<string, string> {
  const index = new Map<string, string>();
  if (!fs.existsSync(root)) return index;
  for (const rel of walk(root)) index.set(rel.toLowerCase(), rel);
  return index;
}

function sameBytes(a: string, b: string): boolean {
  const statA = fs.statSync(a);
  const statB = fs.statSync(b);
  if (statA.size !== statB.size) return false;
  const hash = (file: string): string => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
  return hash(a) === hash(b);
}

export function buildSeasonPack({
  season,
  base,
  out,
  dryRun = false,
  baseAllowlist = null,
}: BuildSeasonPackOptions): SeasonPackSummary {
  if (!fs.existsSync(season)) throw new Error(`No Season 9 Data folder at ${season}`);
  if (!fs.existsSync(base)) throw new Error(`No base game Data folder at ${base}`);
  const seasonRoot = path.resolve(season);
  const outRoot = path.resolve(out);
  if (outRoot === seasonRoot || outRoot.startsWith(seasonRoot + path.sep)) {
    throw new Error('The pack folder must not be inside the Season 9 Data folder.');
  }

  const baseIndex = indexIgnoringCase(base);
  const shipped = baseAllowlist
    ? new Set([...baseAllowlist].map((rel) => rel.replaceAll('\\', '/').toLowerCase()))
    : null;
  const summary: SeasonPackSummary = {
    folders: {},
    taken: 0,
    takenBytes: 0,
    same: 0,
    notShipped: 0,
    outside: 0,
    outsideFolders: [],
  };
  const outside = new Set<string>();

  for (const rel of walk(season)) {
    const top = rel.includes('/') ? rel.slice(0, rel.indexOf('/')) : '';
    if (!isServedFromPack(rel)) {
      summary.outside++;
      outside.add(top || '(top level)');
      continue;
    }

    const key = canonicalFolder(top);
    let folder = summary.folders[key];
    if (!folder) {
      folder = { taken: 0, takenBytes: 0, same: 0, outside: 0 };
      summary.folders[key] = folder;
    }

    const source = path.join(season, rel);
    const baseRel = baseIndex.get(rel.toLowerCase());
    if (baseRel && sameBytes(source, path.join(base, baseRel))) {
      if (!shipped || shipped.has(baseRel.toLowerCase())) {
        folder.same++;
        summary.same++;
        continue;
      }
      summary.notShipped++;
    }

    const size = fs.statSync(source).size;
    folder.taken++;
    folder.takenBytes += size;
    summary.taken++;
    summary.takenBytes += size;
    if (!dryRun) {
      const target = path.join(out, rel);
      fs.mkdirSync(path.dirname(target), { recursive: true });
      fs.copyFileSync(source, target);
    }
  }

  summary.outsideFolders = [...outside].sort();
  return summary;
}

function megabytes(bytes: number): string {
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

export function formatSummary(summary: SeasonPackSummary): string {
  const lines = ['Folder        taken      size   same as base'];
  for (const [name, folder] of Object.entries(summary.folders).sort(([a], [b]) => a.localeCompare(b))) {
    lines.push(`${name.padEnd(12)} ${String(folder.taken).padStart(6)} ${megabytes(folder.takenBytes).padStart(10)} ${String(folder.same).padStart(8)}`);
  }
  lines.push(`Total        ${String(summary.taken).padStart(6)} ${megabytes(summary.takenBytes).padStart(10)} ${String(summary.same).padStart(8)}`);
  if (summary.notShipped) {
    lines.push(`Taken although the same as base (the base allowlist leaves them out): ${summary.notShipped} files`);
  }
  lines.push(`Left out (never served from a pack): ${summary.outside} files in ${summary.outsideFolders.join(', ') || 'no folder'}`);
  return lines.join('\n');
}
