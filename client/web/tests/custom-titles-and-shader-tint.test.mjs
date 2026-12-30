import test from 'node:test';
import assert from 'node:assert/strict';
import {
  DEFAULT_TITLE_COLOR_HEX,
  MAX_EMISSIVE_INTENSITY,
  MAX_RESKIN_CONFIG_BYTES,
  MAX_TITLE_CODE_POINTS,
  TITLE_GLOW_LABELS,
  buildOverheadTitle,
  validateShaderTintConfig,
} from '../public/js/ui/customTitlesAndShaderTint.js';

test('overhead title sanitizes XSS, strips bidi/URLs, preserves VI code points, and caps length', () => {
  const title = buildOverheadTitle({
    rawText: '  <script>alert(1)</script>Chiến Binh\u202E https://evil.example  ',
    colorHex: '#a1b2c3',
    glowTier: 'champion',
    guildCrestGlowAlpha: 1.5,
  });
  assert.equal(title.visible, true);
  assert.equal(title.zeroGameplayStatChange, true);
  assert.equal(title.text.includes('<script>'), false);
  assert.equal(title.text.includes('\u202E'), false);
  assert.equal(title.text.includes('http'), false);
  assert.equal(title.colorHex, '#A1B2C3');
  assert.equal(title.glowBlurPx, 12);
  assert.equal(title.guildCrestGlowAlpha, 1);
  assert.ok(Array.from(title.text).length <= MAX_TITLE_CODE_POINTS);

  const fallbackColor = buildOverheadTitle({
    rawText: 'A & B "Hero"',
    colorHex: 'not-a-color',
    glowTier: 'subtle',
  });
  assert.equal(fallbackColor.colorHex, DEFAULT_TITLE_COLOR_HEX);
  assert.equal(fallbackColor.escapedHtml, 'A &amp; B &quot;Hero&quot;');

  for (const tier of Object.keys(TITLE_GLOW_LABELS)) {
    assert.ok(TITLE_GLOW_LABELS[tier].en.length > 0);
    assert.ok(TITLE_GLOW_LABELS[tier].vi.length > 0);
  }
});

test('shader-tint reskin validator enforces < 5 KB cap, clamps RGB/emissive, and sets statBonus = 0', () => {
  const validJson = JSON.stringify({
    entries: [
      {
        slot: 'wing_main',
        baseTint: { r: 1.8, g: 0.5, b: -0.2 },
        emissiveTint: { r: 0.9, g: 0.7, b: 0.2 },
        emissiveIntensity: 9.0,
        blendStrength: 0.75,
      },
      {
        slot: 'BAD SLOT!!',
        baseTint: { r: 1, g: 1, b: 1 },
      },
    ],
  });
  const ok = validateShaderTintConfig(validJson);
  assert.equal(ok.ok, true);
  assert.equal(ok.statBonus, 0);
  assert.equal(ok.zeroGameplayStatChange, true);
  assert.ok(ok.byteLength <= MAX_RESKIN_CONFIG_BYTES);
  assert.equal(ok.entries.length, 1);
  assert.deepEqual(ok.entries[0].baseTint, { r: 1, g: 0.5, b: 0 });
  assert.equal(ok.entries[0].emissiveIntensity, MAX_EMISSIVE_INTENSITY);

  const oversized = JSON.stringify({ entries: [{ slot: 'wing', pad: 'x'.repeat(MAX_RESKIN_CONFIG_BYTES + 10) }] });
  assert.equal(validateShaderTintConfig(oversized).reason, 'too-large');
  assert.equal(validateShaderTintConfig('{broken').reason, 'invalid-json');
  assert.equal(validateShaderTintConfig('{}').reason, 'invalid-shape');
  assert.equal(validateShaderTintConfig('').reason, 'empty');
});
