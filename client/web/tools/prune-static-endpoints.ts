// Drops the admin panel's static asset routes whose file the package left out.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export interface EndpointEntry {
  Route: string;
  AssetFile: string;
  [key: string]: unknown;
}

export interface EndpointsManifest {
  Endpoints: EndpointEntry[];
  [key: string]: unknown;
}

export interface PruneResult {
  kept: number;
  removed: number;
}

export function pruneEndpoints(
  manifest: EndpointsManifest,
  exists: (assetFile: string) => boolean,
): PruneResult {
  const before = manifest.Endpoints.length;
  manifest.Endpoints = manifest.Endpoints.filter((endpoint) => exists(endpoint.AssetFile));
  return { kept: manifest.Endpoints.length, removed: before - manifest.Endpoints.length };
}

export function pruneServerFolder(serverFolder: string): string[] {
  const webRoot = path.join(serverFolder, 'wwwroot');
  const lines: string[] = [];
  for (const name of fs.readdirSync(serverFolder)) {
    if (!name.endsWith('.staticwebassets.endpoints.json')) continue;
    const file = path.join(serverFolder, name);
    const manifest = JSON.parse(fs.readFileSync(file, 'utf8')) as EndpointsManifest;
    const result = pruneEndpoints(manifest, (asset) => fs.existsSync(path.join(webRoot, asset)));
    fs.writeFileSync(file, JSON.stringify(manifest));
    lines.push(`${name}: ${result.kept} routes kept, ${result.removed} without a file removed`);
  }
  return lines;
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  const folder = process.argv[2];
  if (!folder) {
    console.error('Usage: node --experimental-strip-types prune-static-endpoints.ts <server folder>');
    process.exit(2);
  }
  const lines = pruneServerFolder(folder);
  console.log(lines.length ? lines.join('\n') : `No static asset manifest in ${folder}`);
}
