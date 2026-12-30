// Pure allowlist path resolution & exclusion rules extracted from build-allowlist.mjs (strict TS).
import path from 'node:path';

export const EXCLUDED_NON_GAME_FILE =
  /^(thumbs\.db|desktop\.ini|descript\.ion|\.ds_store)$|\.(psd|attbak|bak|tmp|xcf|pdn|orig)$/i;

/**
 * Returns true when a filename is an OS/editor leftover that must never be shipped in an allowlist.
 */
export function isExcludedNonGameFile(fileName: string): boolean {
  return EXCLUDED_NON_GAME_FILE.test(fileName);
}

/**
 * Resolves a logical game data path (handling slashes, leading `data/`, and packed texture/audio
 * extensions like `.jpg -> .ozj`, `.tga -> .ozt`, `.wav/.mp3/.ogg -> .opus`).
 */
export function resolveAllowlistPath(
  relPath: string,
  allFiles: ReadonlyMap<string, string>,
): string | null {
  let clean = relPath.replace(/\\/g, '/').replace(/^\/+/, '');
  if (clean.toLowerCase().startsWith('data/')) clean = clean.slice(5);
  const lower = clean.toLowerCase();
  const exact = allFiles.get(lower);
  if (exact) return exact;

  const ext = path.posix.extname(lower);
  const stem = ext ? lower.slice(0, -ext.length) : lower;
  if (ext === '.jpg' || ext === '.jpeg') {
    return allFiles.get(`${stem}.ozj`) ?? null;
  }
  if (ext === '.tga') {
    return allFiles.get(`${stem}.ozt`) ?? null;
  }
  if (ext === '.wav' || ext === '.mp3' || ext === '.ogg') {
    return allFiles.get(`${stem}.opus`) ?? null;
  }
  return null;
}

/**
 * Returns the companion `.m4a` path for an audio entry when present in `allFiles`.
 */
export function findCompanionM4a(
  actualRelPath: string,
  allFiles: ReadonlyMap<string, string>,
): string | null {
  const lowerActual = actualRelPath.toLowerCase();
  if (!/\.(opus|wav|mp3|ogg)$/.test(lowerActual)) return null;
  const stem = lowerActual.slice(0, -path.posix.extname(lowerActual).length);
  return allFiles.get(`${stem}.m4a`) ?? null;
}
