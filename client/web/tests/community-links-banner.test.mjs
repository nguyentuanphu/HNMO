import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatCommunityLinksBanner,
  validateCommunityUrl,
} from '../public/js/ui/communityLinksBanner.js';

test('validates only strict https Discord and Zalo prefixes and rejects unsafe URLs', () => {
  assert.equal(
    validateCommunityUrl('https://discord.gg/hnmo', ['https://discord.gg/']),
    'https://discord.gg/hnmo',
  );
  assert.equal(
    validateCommunityUrl('https://discord.com/invite/abc123', ['https://discord.com/invite/']),
    'https://discord.com/invite/abc123',
  );
  assert.equal(
    validateCommunityUrl('https://zalo.me/g/hnmo123', ['https://zalo.me/']),
    'https://zalo.me/g/hnmo123',
  );

  // Reject javascript:, http:, wrong host, empty slug, and embedded credentials.
  assert.equal(validateCommunityUrl('javascript:alert(1)', ['https://discord.gg/']), null);
  assert.equal(validateCommunityUrl('http://discord.gg/hnmo', ['https://discord.gg/']), null);
  assert.equal(validateCommunityUrl('https://evil.example/hnmo', ['https://discord.gg/']), null);
  assert.equal(validateCommunityUrl('https://discord.gg/', ['https://discord.gg/']), null);
  assert.equal(validateCommunityUrl('https://user:pass@discord.gg/hnmo', ['https://discord.gg/']), null);
});

test('hides banner when disabled or empty and formats EN + VI links when valid', () => {
  assert.equal(formatCommunityLinksBanner({ enabled: false, discordUrl: 'https://discord.gg/hnmo' }).visible, false);
  assert.equal(formatCommunityLinksBanner({ enabled: true, discordUrl: 'https://evil.example/x' }).visible, false);
  assert.equal(formatCommunityLinksBanner(null).visible, false);

  const en = formatCommunityLinksBanner(
    {
      enabled: true,
      discordUrl: 'https://discord.gg/hnmo',
      zaloUrl: 'https://zalo.me/g/hnmo',
    },
    'en',
  );
  assert.equal(en.visible, true);
  assert.equal(en.heading, 'HNMO Community');
  assert.equal(en.links.length, 2);
  assert.equal(en.links[0].ariaLabel, 'Join Discord community');
  assert.equal(en.links[1].ariaLabel, 'Join Zalo community');

  const vi = formatCommunityLinksBanner(
    { enabled: true, zaloUrl: 'https://zalo.me/g/hnmo' },
    'vi',
  );
  assert.equal(vi.visible, true);
  assert.equal(vi.heading, 'Cộng đồng HNMO');
  assert.equal(vi.links.length, 1);
  assert.equal(vi.links[0].platform, 'zalo');
  assert.ok(vi.links[0].ariaLabel.includes('Zalo'));
});
