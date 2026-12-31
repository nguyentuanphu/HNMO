// V7 Desktop Client Feature Parity CI check (strict TypeScript).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export type ParityKind = 'desktop' | 'web-only' | 'planned' | 'helper';

export interface ParityEntry {
  kind?: ParityKind | string;
  desktopRml?: string;
  reason?: string;
  group?: number;
  targetRml?: string;
  note?: string;
}

export interface ParityManifest {
  windows?: Record<string, ParityEntry>;
}

export interface ValidateParityInput {
  uiFiles: string[];
  rmlFiles: string[];
  manifest?: ParityManifest;
  strict?: boolean;
}

export function validateParity({
  uiFiles,
  rmlFiles,
  manifest,
  strict = false,
}: ValidateParityInput): string[] {
  const errors: string[] = [];
  const entries = manifest?.windows ?? {};
  const uiSet = new Set(uiFiles);
  const rmlSet = new Set(rmlFiles);

  for (const file of uiFiles) {
    if (!Object.prototype.hasOwnProperty.call(entries, file)) {
      errors.push(`Missing V7 parity manifest entry for client/web/src/ui/${file}`);
    }
  }

  for (const [file, spec] of Object.entries(entries)) {
    if (!uiSet.has(file)) {
      errors.push(`Stale V7 parity manifest entry (file not found in client/web/src/ui): ${file}`);
      continue;
    }

    switch (spec?.kind) {
      case 'desktop':
        if (!spec.desktopRml || !rmlSet.has(spec.desktopRml)) {
          errors.push(`${file}: desktopRml '${spec.desktopRml ?? ''}' not found in client/src/bin/Data/Interface/RmlUi`);
        }
        break;
      case 'web-only':
        if (!spec.reason || typeof spec.reason !== 'string' || !spec.reason.trim()) {
          errors.push(`${file}: web-only entry requires a non-empty reason`);
        }
        break;
      case 'planned':
        if (strict) {
          errors.push(`${file}: still marked 'planned' (group ${spec.group}) under --strict`);
        } else if (!Number.isInteger(spec.group) || (spec.group as number) < 1 || (spec.group as number) > 7 || !spec.targetRml) {
          errors.push(`${file}: planned entry requires group (1-7) and targetRml`);
        }
        break;
      case 'helper':
        if (!spec.note || typeof spec.note !== 'string' || !spec.note.trim()) {
          errors.push(`${file}: helper entry requires a non-empty note`);
        }
        break;
      default:
        errors.push(`${file}: invalid kind '${spec?.kind ?? ''}' (expected desktop|web-only|planned|helper)`);
    }
  }

  return errors;
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  const here = path.dirname(fileURLToPath(import.meta.url));
  const repoRoot = path.resolve(here, '..', '..', '..');
  const uiDir = path.join(repoRoot, 'client', 'web', 'src', 'ui');
  const rmlDir = path.join(repoRoot, 'client', 'src', 'bin', 'Data', 'Interface', 'RmlUi');
  const manifestPath = path.join(here, 'v7-parity-manifest.json');

  const uiFiles = fs.readdirSync(uiDir).filter((f: string) => f.endsWith('.ts')).sort();
  const rmlFiles = fs.readdirSync(rmlDir).filter((f: string) => f.endsWith('.rml')).sort();
  const manifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8')) as ParityManifest;
  const strict = process.argv.includes('--strict');

  const errors = validateParity({ uiFiles, rmlFiles, manifest, strict });
  if (errors.length > 0) {
    console.error(`V7 parity check failed (${errors.length} issue(s)):`);
    for (const err of errors) console.error(`  - ${err}`);
    process.exit(1);
  }
  const counts = Object.values(manifest.windows ?? {}).reduce<Record<string, number>>((acc, s) => {
    const key = String(s.kind ?? 'unknown');
    acc[key] = (acc[key] ?? 0) + 1;
    return acc;
  }, {});
  console.log(`V7 parity check passed (${uiFiles.length} UI modules): ${JSON.stringify(counts)}`);
}
