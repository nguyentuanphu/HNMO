import assert from 'node:assert/strict';
import test from 'node:test';
import { TIER_COLORS, formatItemTooltip } from '../src/ui/itemTooltipFormatter.ts';

test('clamps +0..+15 levels and assigns expected color tiers', () => {
  const plain = formatItemTooltip(
    { nameEn: 'Short Sword', nameVi: 'Kiếm Ngắn', level: 0, season: 'classic' },
    'en',
  );
  assert.equal(plain.title, 'Short Sword');
  assert.equal(plain.tier, 'normal');
  assert.equal(plain.color, TIER_COLORS.normal);

  const clampedHigh = formatItemTooltip(
    { nameEn: 'Dragon Knight Armor', nameVi: 'Giáp Hắc Long', level: 22, season: 's6.3' },
    'vi',
  );
  assert.equal(clampedHigh.title, 'Giáp Hắc Long +15');
  assert.equal(clampedHigh.tier, 'rare');
  assert.equal(clampedHigh.color, TIER_COLORS.rare);

  const clampedLow = formatItemTooltip(
    { nameEn: 'Leather Boots', nameVi: 'Giày Da', level: -3, season: 'classic' },
    'en',
  );
  assert.equal(clampedLow.title, 'Leather Boots');
});

test('formats EN and VI lines for luck, skill, excellent (capped at 6), ancient, harmony, level380, and sockets (capped at 5)', () => {
  const item = {
    nameEn: 'Bone Blade',
    nameVi: 'Kiếm Xương',
    level: 13,
    season: 's6.3',
    skill: true,
    luck: true,
    excellentOptions: [
      { en: 'Excellent Damage Rate +10%', vi: 'Tỉ lệ sát thương hoàn hảo +10%' },
      { en: 'Increase Damage +Level/20', vi: 'Tăng sát thương +Cấp/20' },
      { en: 'Increase Damage +2%', vi: 'Tăng sát thương +2%' },
      { en: 'Increase Attack Speed +7', vi: 'Tăng tốc độ tấn công +7' },
      { en: 'Life after hunting monsters +Life/8', vi: 'Hồi máu khi diệt quái +HP/8' },
      { en: 'Mana after hunting monsters +Mana/8', vi: 'Hồi mana khi diệt quái +MP/8' },
      { en: 'Overflow Option Ignored', vi: 'Tùy chọn vượt giới hạn bị bỏ qua' },
    ],
    ancientSet: { nameEn: 'Hyon', nameVi: 'Hyon', bonusEn: 'Stamina +10', bonusVi: 'Sức bền +10' },
    harmonyOption: { en: 'Critical Damage +30', vi: 'Sát thương chí mạng +30' },
    level380Options: [{ en: 'Additional Damage +200', vi: 'Sát thương phụ +200' }],
    socketSlots: [
      { filled: true, labelEn: 'Fire (Attack +35)', labelVi: 'Lửa (Tấn công +35)' },
      { filled: false },
      { filled: false },
      { filled: false },
      { filled: false },
      { filled: true, labelEn: 'Should be ignored', labelVi: 'Bị bỏ qua' },
    ],
  };

  const en = formatItemTooltip(item, 'en');
  assert.equal(en.tier, 'ancient');
  assert.equal(en.color, TIER_COLORS.ancient);
  assert.equal(en.lines.filter((l) => l.kind === 'excellent').length, 6);
  assert.equal(en.lines.filter((l) => l.kind === 'socket').length, 5);
  assert.ok(en.lines.some((l) => l.text.includes('Ancient Set: Hyon')));
  assert.ok(en.lines.some((l) => l.text.includes('Harmony: Critical Damage +30')));
  assert.ok(en.lines.some((l) => l.text.includes('Lv.380: Additional Damage +200')));
  assert.ok(en.lines.some((l) => l.text === 'Socket 1: Fire (Attack +35)'));
  assert.ok(en.lines.some((l) => l.text === 'Socket 2: Empty'));

  const vi = formatItemTooltip(item, 'vi');
  assert.ok(vi.lines.some((l) => l.text.includes('Kỹ năng (Skill)')));
  assert.ok(vi.lines.some((l) => l.text.includes('May mắn')));
  assert.ok(vi.lines.some((l) => l.text.includes('Bộ Cổ Đại: Hyon')));
  assert.ok(vi.lines.some((l) => l.text.includes('Đá Tạo Hóa:')));
  assert.ok(vi.lines.some((l) => l.text.includes('Cấp 380:')));
  assert.ok(vi.lines.some((l) => l.text === 'Lỗ Socket 2: Trống'));
});

test('strictly hides S9 Pentagram and Errtel lines on Classic and S6.3 realms, shows them on S9', () => {
  const pentagramItem = {
    nameEn: 'Etramu Scroll',
    nameVi: 'Cuộn Etramu',
    level: 9,
    pentagramElement: 'fire',
    errtels: [{ rank: 3, labelEn: 'Elemental Attack +18', labelVi: 'Tấn công nguyên tố +18' }],
  };

  for (const hiddenSeason of ['classic', 's6.3']) {
    const res = formatItemTooltip({ ...pentagramItem, season: hiddenSeason }, 'en');
    assert.equal(res.lines.some((l) => l.kind === 'pentagram' || l.kind === 'errtel'), false);
    assert.notEqual(res.tier, 'elemental');
  }

  const s9En = formatItemTooltip({ ...pentagramItem, season: 's9' }, 'en');
  assert.equal(s9En.tier, 'elemental');
  assert.equal(s9En.color, TIER_COLORS.elemental);
  assert.ok(s9En.lines.some((l) => l.text === 'Pentagram Element: Fire'));
  assert.ok(s9En.lines.some((l) => l.text === 'Errtel Rank 3: Elemental Attack +18'));

  const s9Vi = formatItemTooltip({ ...pentagramItem, season: 's9' }, 'vi');
  assert.ok(s9Vi.lines.some((l) => l.text === 'Nguyên tố Pentagram: Lửa'));
  assert.ok(s9Vi.lines.some((l) => l.text === 'Errtel Hạng 3: Tấn công nguyên tố +18'));
});
