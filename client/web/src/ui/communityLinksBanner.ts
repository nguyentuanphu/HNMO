// Strict TS formatter and URL validator (EN + VI) for Hub-driven Discord and
// Zalo community links. Allows only https://discord.gg/, https://discord.com/invite/,
// and https://zalo.me/ URLs; hidden when disabled or no valid link exists.
// Zero deps, strict TS.

export type CommunityLocale = 'en' | 'vi';

export interface CommunityLinksConfig {
  enabled?: boolean;
  discordUrl?: string | null;
  zaloUrl?: string | null;
}

export interface ValidatedCommunityLink {
  platform: 'discord' | 'zalo';
  label: string;
  href: string;
  ariaLabel: string;
}

export interface FormattedCommunityBanner {
  visible: boolean;
  heading: string;
  links: ValidatedCommunityLink[];
}

const DISCORD_PREFIXES = ['https://discord.gg/', 'https://discord.com/invite/'] as const;
const ZALO_PREFIXES = ['https://zalo.me/'] as const;

export function validateCommunityUrl(
  rawUrl: string | null | undefined,
  allowedPrefixes: readonly string[],
): string | null {
  if (typeof rawUrl !== 'string') {
    return null;
  }
  const trimmed = rawUrl.trim();
  if (trimmed.length === 0) {
    return null;
  }
  const lower = trimmed.toLowerCase();
  const hasAllowedPrefix = allowedPrefixes.some((prefix) => lower.startsWith(prefix));
  if (!hasAllowedPrefix) {
    return null;
  }
  try {
    const parsed = new URL(trimmed);
    if (parsed.protocol !== 'https:' || parsed.username || parsed.password) {
      return null;
    }
    if (parsed.pathname.length <= 1) {
      return null;
    }
    const normalized = parsed.toString();
    const normLower = normalized.toLowerCase();
    if (!allowedPrefixes.some((prefix) => normLower.startsWith(prefix))) {
      return null;
    }
    return normalized;
  } catch {
    return null;
  }
}

export function formatCommunityLinksBanner(
  config: CommunityLinksConfig | null | undefined,
  locale: CommunityLocale = 'en',
): FormattedCommunityBanner {
  const isVi = locale === 'vi';
  const heading = isVi ? 'Cộng đồng HNMO' : 'HNMO Community';

  if (!config || config.enabled === false) {
    return { visible: false, heading, links: [] };
  }

  const links: ValidatedCommunityLink[] = [];

  const discordHref = validateCommunityUrl(config.discordUrl, DISCORD_PREFIXES);
  if (discordHref) {
    links.push({
      platform: 'discord',
      label: 'Discord',
      href: discordHref,
      ariaLabel: isVi ? 'Tham gia cộng đồng Discord' : 'Join Discord community',
    });
  }

  const zaloHref = validateCommunityUrl(config.zaloUrl, ZALO_PREFIXES);
  if (zaloHref) {
    links.push({
      platform: 'zalo',
      label: 'Zalo',
      href: zaloHref,
      ariaLabel: isVi ? 'Tham gia cộng đồng Zalo' : 'Join Zalo community',
    });
  }

  return {
    visible: links.length > 0,
    heading,
    links,
  };
}
