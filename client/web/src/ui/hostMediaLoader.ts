// Fail-closed loader for Hub-hosted brand studio pictures and name (HNMO-BRAND-PACK-V1,
// hub-brain:cloud-brand-studio). Off by default on the server; returns null when disabled,
// unreachable, or malformed.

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

  if (pack.serverName.trim().length > 0) {
    doc.title = pack.serverName.trim();
  }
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
