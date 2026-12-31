// Fail-closed loader for Hub-hosted map overrides (map-studio:enabled) and brand studio pictures
// (hub-brain:cloud-brand-studio). Both default to OFF on the server and return null/vanilla here
// whenever disabled, unreachable, malformed, or out of bounds.

import type { WorldObject } from '../formats.js';
import type { WorldData } from '../world.js';
import {
  applyObjectOverrides,
  applyTileOverrides,
  parseMapOverridePayload,
  type MapObjectInstance,
  type VerifiedMapOverridePayload,
} from './mapOverrideRenderer.ts';

const TERRAIN_SAFEZONE = 0x01;
const TERRAIN_NOMOVE = 0x04;

const HOST_MEDIA_TIMEOUT_MS = 2000;
const BRAND_CDN_PREFIX = 'https://download.hnmo.au/brand/';

export interface HostBrandAsset {
  slot: string;
  url: string;
  sha256: string;
}

export interface HostBrandPack {
  serverName: string;
  tagline: { en: string; vi: string };
  assets: HostBrandAsset[];
}

export async function loadVerifiedMapOverride(
  mapId: number,
  seasonCode: string,
  fetchImpl: typeof fetch = fetch,
): Promise<VerifiedMapOverridePayload | null> {
  if (!Number.isInteger(mapId) || mapId < 0) {
    return null;
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), HOST_MEDIA_TIMEOUT_MS);
  try {
    const url = `/api/website/map-override?mapId=${encodeURIComponent(String(mapId))}&season=${encodeURIComponent(seasonCode || 's6')}`;
    const response = await fetchImpl(url, { cache: 'no-store', signal: controller.signal });
    if (!response.ok) {
      return null;
    }

    const body = (await response.json()) as {
      enabled?: unknown;
      isVanilla?: unknown;
      payload?: unknown;
    } | null;
    if (!body || body.enabled !== true || body.isVanilla === true || !body.payload) {
      return null;
    }

    const parsed = parseMapOverridePayload(JSON.stringify(body.payload), {
      enabled: true,
      expectedMapId: mapId,
      seasonCode: seasonCode || 's6',
    });
    return parsed.ok ? parsed.payload : null;
  } catch {
    return null;
  } finally {
    clearTimeout(timer);
  }
}

export function applyMapOverrideToWorldData(
  data: Pick<WorldData, 'flags' | 'objects'>,
  payload: VerifiedMapOverridePayload,
  options: { lowSpec?: boolean } = {},
): void {
  if (payload.tileOverrides.length > 0) {
    data.flags = applyTileOverrides(data.flags, payload.tileOverrides, {
      SAFEZONE: TERRAIN_SAFEZONE,
      WALL: TERRAIN_NOMOVE,
      PK_FREE: 0,
    });
  }

  if (payload.objectOverrides.length > 0) {
    const instances: MapObjectInstance[] = data.objects.map((obj, index) => ({
      instanceRef: `obj-${index}`,
      objectId: obj.type,
      position: { x: obj.position[0], y: obj.position[1], z: obj.position[2] },
      rotation: { x: obj.angle[0], y: obj.angle[1], z: obj.angle[2] },
      scale: obj.scale,
    }));
    const updated = applyObjectOverrides(instances, payload.objectOverrides, options);
    data.objects = updated.map<WorldObject>((inst) => ({
      type: inst.objectId,
      position: [inst.position.x, inst.position.y, inst.position.z],
      angle: [inst.rotation.x, inst.rotation.y, inst.rotation.z],
      scale: inst.scale,
    }));
  }
}

export async function loadVerifiedBrandPack(
  fetchImpl: typeof fetch = fetch,
): Promise<HostBrandPack | null> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), HOST_MEDIA_TIMEOUT_MS);
  try {
    const response = await fetchImpl('/api/website/brand-pack', {
      cache: 'no-store',
      signal: controller.signal,
    });
    if (!response.ok) {
      return null;
    }

    const body = (await response.json()) as {
      enabled?: unknown;
      serverName?: unknown;
      tagline?: { en?: unknown; vi?: unknown };
      assets?: Array<{ slot?: unknown; url?: unknown; sha256?: unknown }>;
    } | null;
    if (!body || body.enabled !== true) {
      return null;
    }

    const assets: HostBrandAsset[] = [];
    if (Array.isArray(body.assets)) {
      for (const item of body.assets) {
        if (
          typeof item?.slot === 'string'
          && typeof item?.url === 'string'
          && item.url.startsWith(BRAND_CDN_PREFIX)
        ) {
          assets.push({
            slot: item.slot,
            url: item.url,
            sha256: typeof item.sha256 === 'string' ? item.sha256 : '',
          });
        }
      }
    }

    return {
      serverName: typeof body.serverName === 'string' ? body.serverName : '',
      tagline: {
        en: typeof body.tagline?.en === 'string' ? body.tagline.en : '',
        vi: typeof body.tagline?.vi === 'string' ? body.tagline.vi : '',
      },
      assets,
    };
  } catch {
    return null;
  } finally {
    clearTimeout(timer);
  }
}

export function applyBrandPackToDocument(
  pack: HostBrandPack | null,
  doc: Document = document,
): void {
  if (!pack) {
    return;
  }

  const rootStyle = doc.documentElement?.style;
  const webBg = pack.assets.find((a) => a.slot === 'web_bg');
  const logo = pack.assets.find((a) => a.slot === 'logo');
  const icon = pack.assets.find((a) => a.slot === 'icon');

  if (rootStyle && webBg) {
    rootStyle.setProperty('--hnmo-brand-bg', `url("${webBg.url}")`);
  }
  if (rootStyle && logo) {
    rootStyle.setProperty('--hnmo-brand-logo', `url("${logo.url}")`);
  }
  if (icon && doc.head) {
    const link = doc.querySelector<HTMLLinkElement>('link[rel="icon"]');
    if (link) {
      link.href = icon.url;
    }
  }
}
