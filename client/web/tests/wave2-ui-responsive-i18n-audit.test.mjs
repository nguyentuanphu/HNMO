import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ALL_CLASS_CODES,
  getAutoPlayClassPreset,
  getLootFilterToggles,
} from '../public/js/ui/autoPlayPresetsAndLoot.js';
import { formatCommunityLinksBanner } from '../public/js/ui/communityLinksBanner.js';
import {
  buildDisclaimerModalModel,
  canEnterCrossHostArena,
} from '../public/js/ui/crossHostDisclaimerModal.js';
import { getHdVisualsTierOptions } from '../public/js/ui/hdVisualsProfile.js';
import { getHdEffectsOptions } from '../public/js/ui/itemUpgradeVisualProfile.js';
import { evaluateCrossHostVenueGate } from '../public/js/ui/wave2SchemaContracts.js';

const MOBILE_MAX_BUTTON_CHARS = 32; // fits cleanly inside 390px modal/row with padding
const MOBILE_MAX_HEADING_CHARS = 48;
const MOBILE_MAX_TOGGLE_CHARS = 38;
const MOBILE_MAX_BODY_CHARS = 220; // wraps cleanly within 390x844 modal without clipping

test('all 5 Wave 2 UI surfaces have complete EN + VI parity with zero empty or stray placeholder strings', () => {
  // 1. Community Links
  const commEn = formatCommunityLinksBanner(
    { enabled: true, discordUrl: 'https://discord.gg/hnmo', zaloUrl: 'https://zalo.me/g/hnmo' },
    'en',
  );
  const commVi = formatCommunityLinksBanner(
    { enabled: true, discordUrl: 'https://discord.gg/hnmo', zaloUrl: 'https://zalo.me/g/hnmo' },
    'vi',
  );
  assert.equal(commEn.links.length, commVi.links.length);
  assert.ok(commEn.heading.trim().length > 0 && commVi.heading.trim().length > 0);
  for (let i = 0; i < commEn.links.length; i++) {
    assert.ok(commEn.links[i].label.trim().length > 0);
    assert.ok(commVi.links[i].label.trim().length > 0);
    assert.ok(commEn.links[i].ariaLabel.trim().length > 0);
    assert.ok(commVi.links[i].ariaLabel.trim().length > 0);
  }

  // 2. HD Visuals & +7..+15 Glow
  const hdEn = getHdVisualsTierOptions('en');
  const hdVi = getHdVisualsTierOptions('vi');
  const glowEn = getHdEffectsOptions('en');
  const glowVi = getHdEffectsOptions('vi');
  assert.equal(hdEn.length, hdVi.length);
  assert.equal(glowEn.length, glowVi.length);
  for (const list of [hdEn, hdVi, glowEn, glowVi]) {
    for (const opt of list) {
      assert.ok(opt.label.trim().length > 0);
      assert.ok(opt.description.trim().length > 0);
      assert.equal(/\{\d+\}|TODO|FIXME|undefined/.test(opt.label + opt.description), false);
    }
  }

  // 3. AutoPlay Class Presets (all 7 classes)
  for (const code of ALL_CLASS_CODES) {
    const p = getAutoPlayClassPreset(code);
    assert.ok(p.nameEn.trim().length > 0);
    assert.ok(p.nameVi.trim().length > 0);
    assert.notEqual(p.nameEn, p.nameVi, `preset ${code} should have distinct VI label`);
  }

  // 4. Smart Loot Filter toggles
  const lootEn = getLootFilterToggles('en');
  const lootVi = getLootFilterToggles('vi');
  assert.equal(lootEn.length, lootVi.length);
  for (let i = 0; i < lootEn.length; i++) {
    assert.equal(lootEn[i].key, lootVi[i].key);
    assert.ok(lootEn[i].label.trim().length > 0);
    assert.ok(lootVi[i].label.trim().length > 0);
  }

  // 5. Cross-Host Disclaimer Modal
  const gateOn = evaluateCrossHostVenueGate({
    hubMasterGateState: 'on',
    enabled: true,
    hostOptInEnabled: true,
  });
  const modEn = buildDisclaimerModalModel(gateOn, null, 'en');
  const modVi = buildDisclaimerModalModel(gateOn, null, 'vi');
  assert.equal(modEn.sections.length, 3);
  assert.equal(modVi.sections.length, 3);
  for (const m of [modEn, modVi]) {
    assert.ok(m.title.trim().length > 0);
    assert.ok(m.checkboxLabel.trim().length > 0);
    assert.ok(m.confirmLabel.trim().length > 0);
    assert.ok(m.cancelLabel.trim().length > 0);
  }
});

test('Wave 2 VI/EN labels fit 390x844 mobile and 1280x720 desktop overflow budgets', () => {
  for (const locale of ['en', 'vi']) {
    const comm = formatCommunityLinksBanner(
      { enabled: true, discordUrl: 'https://discord.gg/hnmo', zaloUrl: 'https://zalo.me/g/hnmo' },
      locale,
    );
    assert.ok(comm.heading.length <= MOBILE_MAX_HEADING_CHARS);

    for (const opt of [...getHdVisualsTierOptions(locale), ...getHdEffectsOptions(locale)]) {
      assert.ok(opt.label.length <= MOBILE_MAX_BUTTON_CHARS, `${locale} option too long: ${opt.label}`);
      assert.ok(opt.description.length <= MOBILE_MAX_BODY_CHARS);
    }

    for (const toggle of getLootFilterToggles(locale)) {
      assert.ok(
        toggle.label.length <= MOBILE_MAX_TOGGLE_CHARS,
        `${locale} loot toggle too long: ${toggle.label}`,
      );
    }

    const gateOn = evaluateCrossHostVenueGate({
      hubMasterGateState: 'on',
      enabled: true,
      hostOptInEnabled: true,
    });
    const modal = buildDisclaimerModalModel(gateOn, null, locale);
    assert.ok(modal.title.length <= MOBILE_MAX_HEADING_CHARS, `${locale} modal title too long`);
    assert.ok(
      modal.confirmLabel.length <= MOBILE_MAX_BUTTON_CHARS,
      `${locale} confirm button too long`,
    );
    assert.ok(
      modal.cancelLabel.length <= MOBILE_MAX_BUTTON_CHARS,
      `${locale} cancel button too long`,
    );
    for (const sec of modal.sections) {
      assert.ok(sec.heading.length <= MOBILE_MAX_HEADING_CHARS);
      assert.ok(sec.body.length <= MOBILE_MAX_BODY_CHARS);
    }
  }
});

test('Cross-Host Arena remains strictly hidden and fail-closed when enabled: false', () => {
  const closedStates = [
    null,
    undefined,
    { hubMasterGateState: 'off', enabled: false, hostOptInEnabled: false },
    { hubMasterGateState: 'on', enabled: false, hostOptInEnabled: true },
    { hubMasterGateState: 'pilot', enabled: true, hostOptInEnabled: false },
  ];

  for (const state of closedStates) {
    const gate = evaluateCrossHostVenueGate(state, 'vi');
    assert.equal(gate.clientMenuVisible, false);
    assert.equal(buildDisclaimerModalModel(gate, null, 'vi').visible, false);
    const entry = canEnterCrossHostArena(gate, null, true, 'vi');
    assert.equal(entry.canEnter, false);
    assert.equal(entry.reason, 'gate-closed');
  }
});
