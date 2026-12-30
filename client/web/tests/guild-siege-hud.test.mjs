import assert from 'node:assert/strict';
import test from 'node:test';
import {
  clampScore,
  escapeHudText,
  formatCastleSiegeHud,
  formatGuildWarHud,
  formatSealTimer,
} from '../src/ui/guildSiegeHudFormatter.ts';

test('escapes XSS payloads and safely handles null/empty guild names', () => {
  assert.equal(escapeHudText('<script>alert("x")</script>'), '&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt;');

  const war = formatGuildWarHud(
    { guildA: '<img src=x>', guildB: null, scoreA: 120, scoreB: -5 },
    'en',
  );
  assert.equal(war.guildA, '&lt;img src=x&gt;');
  assert.equal(war.guildB, 'Unclaimed');
  assert.equal(war.scoreA, 100);
  assert.equal(war.scoreB, 0);
  assert.equal(war.scoreText, '&lt;img src=x&gt; 100 - 0 Unclaimed');

  const warVi = formatGuildWarHud({ guildA: '', guildB: 'Dragons', scoreA: 12, scoreB: 18 }, 'vi');
  assert.equal(warVi.guildA, 'Chưa có hội');
  assert.equal(warVi.scoreText, 'Chưa có hội 12 - 18 Dragons');
});

test('clamps Guild War score strictly to 0..100 and formats seal timer', () => {
  assert.equal(clampScore(150), 100);
  assert.equal(clampScore(-1), 0);
  assert.equal(clampScore(Number.NaN), 0);
  assert.equal(clampScore(42.9), 42);

  assert.equal(formatSealTimer(0), '00:00');
  assert.equal(formatSealTimer(-5000), '00:00');
  assert.equal(formatSealTimer(61_000), '01:01');
});

test('formats Castle Siege HUD phase, crown holder, role badge, and counts in EN and VI', () => {
  const en = formatCastleSiegeHud(
    {
      phase: 'battle',
      crownHolder: 'Kings',
      sealRemainingMs: 125_000,
      playerRole: 'attacker',
      attackerCount: 3,
      defenderCount: 1,
    },
    'en',
  );
  assert.equal(en.phaseLabel, 'Siege Active');
  assert.equal(en.crownHolderText, 'Crown Holder: Kings');
  assert.equal(en.sealTimerText, '02:05');
  assert.equal(en.roleBadge, 'Attacker');
  assert.equal(en.countsText, 'ATK: 3 · DEF: 1');

  const vi = formatCastleSiegeHud(
    {
      phase: 'registration',
      crownHolder: undefined,
      playerRole: 'defender',
      attackerCount: 2,
      defenderCount: 1,
    },
    'vi',
  );
  assert.equal(vi.phaseLabel, 'Đăng ký');
  assert.equal(vi.crownHolderText, 'Giữ Vương Miện: Chưa có hội');
  assert.equal(vi.roleBadge, 'Thủ Thành');
  assert.equal(vi.countsText, 'Công: 2 · Thủ: 1');
});
