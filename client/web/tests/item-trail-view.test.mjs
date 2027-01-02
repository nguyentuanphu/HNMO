import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ITEM_TRAIL_CATEGORIES,
  ITEM_TRAIL_CLOSE_MIN_PX,
  buildItemTrailView,
  isItemTrailTabVisible,
  sanitizeItemTrailQuery,
} from '../public/js/itemTrailView.js';

const SAMPLE_ITEMS = [
  {
    timestampUtc: '2026-12-30T12:18:04Z',
    eventType: 'box',
    characterName: 'Knight<Demo>',
    sourceLabel: 'Box of Kundun +5',
    isFunClone: true,
    itemSummary: {
      itemGroup: 0,
      itemNumber: 19,
      itemName: { en: 'Sword of Destruction', vi: 'Kiếm Hủy Diệt' },
      upgradeLevel: 13,
      hasSkill: true,
      hasLuck: true,
      additionalOptionLevel: 4,
      excellentOptions: ['exc_rate_10pct'],
      ancientSetName: null,
      harmonyOption: 'harm_min_dmg',
      has380Option: true,
      socketOptions: ['fire_lv1'],
      classRequirements: ['BK', 'MG'],
    },
  },
  {
    timestampUtc: '2026-12-30T12:19:00Z',
    eventType: 'resonance',
    characterName: 'ElfDemo',
    sourceLabel: 'Seed Master',
    isFunClone: false,
    itemSummary: {
      itemGroup: 12,
      itemNumber: 100,
      itemName: { en: 'Fire Sphere', vi: 'Ngọc Lửa' },
      upgradeLevel: 0,
      hasSkill: false,
      hasLuck: false,
      additionalOptionLevel: 0,
      excellentOptions: [],
      ancientSetName: null,
      harmonyOption: null,
      has380Option: false,
      socketOptions: ['fire_lv1'],
      classRequirements: [],
    },
  },
];

test('SIT-T01..SIT-T05: enforces default OFF, 5 recorded pills, Classic purity, masking, XSS escape, VI search, and mobile bottom sheet', () => {
  assert.equal(ITEM_TRAIL_CATEGORIES.length, 5);
  assert.equal(isItemTrailTabVisible(false, true), false);
  assert.equal(isItemTrailTabVisible(true, false), false);
  assert.equal(isItemTrailTabVisible(true, true), true);

  const offView = buildItemTrailView({
    hubSwitchEnabled: false,
    hostEnabled: true,
    realm: 's6',
    maskedNames: false,
    items: SAMPLE_ITEMS,
    eventFilter: 'all',
    itemQuery: '',
    viewportWidth: 1280,
    selectedIndex: 0,
    locale: 'vi',
  });
  assert.equal(offView.visible, false);
  assert.equal(offView.navTabRendered, false);

  // Masked names disable character query to prevent unmasking brute force.
  const q = sanitizeItemTrailQuery({
    fromDate: '../etc/passwd',
    toDate: '2026-12-30',
    character: 'Knight',
    itemQuery: '<script>kiem huy diet</script>',
    eventType: 'box',
    maskedNames: true,
    retentionDays: 7,
  });
  assert.equal(q.fromDate, '');
  assert.equal(q.toDate, '2026-12-30');
  assert.equal(q.character, '');
  assert.equal(q.eventType, 'box');

  // Classic 0.97d hides resonance category and strips post-0.97d options.
  const classicMobile = buildItemTrailView({
    hubSwitchEnabled: true,
    hostEnabled: true,
    realm: 'classic',
    maskedNames: true,
    items: SAMPLE_ITEMS,
    eventFilter: 'all',
    itemQuery: 'kiem huy diet', // diacritic-insensitive match for 'Kiếm Hủy Diệt'
    viewportWidth: 390,
    selectedIndex: 0,
    locale: 'vi',
  });
  assert.equal(classicMobile.pills.length, 5);
  assert.equal(classicMobile.characterFilterDisabled, true);
  assert.equal(classicMobile.tooltipMode, 'bottom-sheet');
  assert.equal(classicMobile.closeButtonMinPx, ITEM_TRAIL_CLOSE_MIN_PX);
  assert.equal(classicMobile.rows.length, 1);
  assert.equal(classicMobile.rows[0].characterName, 'Knight&lt;Demo&gt;');
  assert.equal(classicMobile.rows[0].funCloneBadge, '[Vui/Bản sao]');
  assert.equal(classicMobile.rows[0].harmonyOption, null);
  assert.equal(classicMobile.rows[0].has380Option, false);
  assert.deepEqual(classicMobile.rows[0].socketOptions, []);
  assert.equal(classicMobile.preview?.itemName, 'Kiếm Hủy Diệt');
});
