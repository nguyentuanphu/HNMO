// Minifies HNMO server/Razor JS assets in a published server folder via esbuild and updates
// *.staticwebassets.endpoints.json (Content-Length, ETag, Last-Modified, integrity, fingerprint).
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const VENDOR_JS_BASENAMES = new Set(['Stats.js', 'system-production.js']);

export interface NameValuePair {
  Name: string;
  Value: string;
}

export interface StaticEndpoint {
  Route?: string;
  AssetFile: string;
  ResponseHeaders?: NameValuePair[];
  EndpointProperties?: NameValuePair[];
}

export interface StaticEndpointsManifest {
  Endpoints?: StaticEndpoint[];
}

export interface MinifiedAssetMeta {
  relPath: string;
  before: number;
  after: number;
  sha256Base64: string;
  fingerprint: string;
  lastModified: string;
}

export type JsTransformFn = (
  source: string,
  options: { minify: boolean; target: string; sourcemap: boolean },
) => Promise<{ code: string }>;

export interface MinifyFolderOptions {
  transform?: JsTransformFn;
}

export interface MinifyFolderResult {
  minified: MinifiedAssetMeta[];
  manifestsUpdated: number;
}

export function shouldMinifyServerJs(relPath: string): boolean {
  const norm = relPath.replace(/\\/g, '/');
  if (!norm.toLowerCase().endsWith('.js') || norm.toLowerCase().endsWith('.min.js')) {
    return false;
  }
  if (!/^_content\/HNMO\.Web\.[^/]+\//i.test(norm) && !/^js\//i.test(norm)) {
    return false;
  }
  return !VENDOR_JS_BASENAMES.has(path.posix.basename(norm));
}

export function computeStaticFingerprint(bytes: Uint8Array): string {
  const hex = createHash('sha256').update(bytes).digest('hex');
  return BigInt(`0x${hex.slice(0, 16)}`).toString(36).slice(0, 10).padStart(10, '0');
}

function walkFiles(dir: string, out: string[] = []): string[] {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, out);
    } else if (entry.isFile()) {
      out.push(full);
    }
  }
  return out;
}

export function updateStaticAssetEndpoints(
  manifest: StaticEndpointsManifest,
  updatedAssets: Map<string, MinifiedAssetMeta>,
): number {
  let updatedCount = 0;
  for (const endpoint of manifest.Endpoints ?? []) {
    const meta = updatedAssets.get(endpoint.AssetFile);
    if (!meta) continue;
    updatedCount++;

    for (const header of endpoint.ResponseHeaders ?? []) {
      if (header.Name === 'Content-Length') {
        header.Value = String(meta.after);
      } else if (header.Name === 'ETag') {
        header.Value = `"${meta.sha256Base64}"`;
      } else if (header.Name === 'Last-Modified') {
        header.Value = meta.lastModified;
      }
    }

    const fpProp = (endpoint.EndpointProperties ?? []).find((p) => p.Name === 'fingerprint');
    const oldFp = fpProp?.Value;
    if (fpProp) {
      fpProp.Value = meta.fingerprint;
    }
    if (oldFp && typeof endpoint.Route === 'string' && endpoint.Route.includes(`.${oldFp}.`)) {
      endpoint.Route = endpoint.Route.replace(`.${oldFp}.`, `.${meta.fingerprint}.`);
    }

    const integProp = (endpoint.EndpointProperties ?? []).find((p) => p.Name === 'integrity');
    if (integProp) {
      integProp.Value = `sha256-${meta.sha256Base64}`;
    }
  }
  return updatedCount;
}

export async function minifyServerFolder(
  serverFolder: string,
  options: MinifyFolderOptions = {},
): Promise<MinifyFolderResult> {
  const webRoot = path.join(serverFolder, 'wwwroot');
  if (!fs.existsSync(webRoot)) {
    return { minified: [], manifestsUpdated: 0 };
  }

  let transformFn: JsTransformFn | undefined = options.transform;
  if (!transformFn) {
    const esbuild = await import('esbuild');
    transformFn = esbuild.transform as JsTransformFn;
  }

  const updatedAssets = new Map<string, MinifiedAssetMeta>();
  const minified: MinifiedAssetMeta[] = [];

  for (const fullPath of walkFiles(webRoot)) {
    const relPath = path.relative(webRoot, fullPath).replace(/\\/g, '/');
    if (!shouldMinifyServerJs(relPath)) continue;

    const origBytes = fs.readFileSync(fullPath);
    const origText = origBytes.toString('utf8');
    const result = await transformFn(origText, {
      minify: true,
      target: 'es2022',
      sourcemap: false,
    });

    const cleanedCode = result.code.replace(/\r?\n?\/\/# sourceMappingURL=[^\r\n]*/g, '');
    const outBytes = Buffer.from(cleanedCode, 'utf8');
    const hadSourceMapComment = origText !== cleanedCode && /\/\/#\s*sourceMappingURL=/i.test(origText);
    if (outBytes.length >= origBytes.length && !hadSourceMapComment) {
      continue;
    }

    fs.writeFileSync(fullPath, outBytes);
    const stat = fs.statSync(fullPath);
    const sha256Base64 = createHash('sha256').update(outBytes).digest('base64');
    const meta: MinifiedAssetMeta = {
      relPath,
      before: origBytes.length,
      after: outBytes.length,
      sha256Base64,
      fingerprint: computeStaticFingerprint(outBytes),
      lastModified: new Date(stat.mtimeMs).toUTCString(),
    };
    updatedAssets.set(relPath, meta);
    minified.push(meta);
  }

  let manifestsUpdated = 0;
  if (updatedAssets.size > 0) {
    for (const name of fs.readdirSync(serverFolder)) {
      if (!name.endsWith('.staticwebassets.endpoints.json')) continue;
      const manifestPath = path.join(serverFolder, name);
      const manifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8')) as StaticEndpointsManifest;
      const touched = updateStaticAssetEndpoints(manifest, updatedAssets);
      if (touched > 0) {
        fs.writeFileSync(manifestPath, JSON.stringify(manifest));
        manifestsUpdated++;
      }
    }
  }

  return { minified, manifestsUpdated };
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  const folder = process.argv[2];
  if (!folder) {
    console.error('Usage: node --experimental-strip-types minify-server-js.ts <server folder>');
    process.exit(2);
  }
  const { minified, manifestsUpdated } = await minifyServerFolder(folder);
  const totalBefore = minified.reduce((acc, item) => acc + item.before, 0);
  const totalAfter = minified.reduce((acc, item) => acc + item.after, 0);
  console.log(
    `Minified ${minified.length} server JS asset(s) (${totalBefore} -> ${totalAfter} bytes); updated ${manifestsUpdated} manifest(s)`,
  );
}
