import { test, expect } from '@playwright/test';

test('offlevel untouched fields: omit missing town, hydrate once, preserve early edits, flush early save', async ({ page }) => {
  const pageErrors: string[] = [];
  page.on('pageerror', (err) => pageErrors.push(err.stack || err.message));
  await page.goto('/index.html');
  const res = await page.evaluate(async () => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason('s6')));
    await (await load('i18n')).setLanguage('en');

    const { AutoPlayHnmoTabs } = await load('ui/autoPlayHnmoTabs');
    const { AutoPlayPrefsClient, AUTO_PLAY_PREFS_GROUP, AUTO_PLAY_PREFS_RESPONSE } = await load('game/autoPlayPrefs');
    const { defaultExtrasSettings } = await load('game/autoPlayExtras');
    const { initialAutoPlayConfig } = await load('game/autoPlayConfig');

    const makeReply = (obj: Record<string, unknown>) => {
      const json = new TextEncoder().encode(JSON.stringify(obj));
      const frame = new Uint8Array(5 + json.length);
      frame[0] = 0xc2;
      frame[1] = (frame.length >> 8) & 0xff;
      frame[2] = frame.length & 0xff;
      frame[3] = AUTO_PLAY_PREFS_GROUP;
      frame[4] = AUTO_PLAY_PREFS_RESPONSE;
      frame.set(json, 5);
      return frame;
    };

    const makeSetup = (townAllowed = true) => {
      const sent: Record<string, unknown>[] = [];
      const prefs = new AutoPlayPrefsClient((bytes: Uint8Array) => {
        sent.push(JSON.parse(new TextDecoder().decode(bytes.subarray(5))));
        return true;
      });
      let savedSettings = defaultExtrasSettings();
      const extras = {
        get settings() { return savedSettings; },
        stats: { startedAt: 0, elapsedMs: 0, kills: 0, expGained: 0, zenGained: 0, townTrips: 0, jewelDeposits: 0, potionsDrunk: 0, rarePickups: 0 },
        policy: { enabled: true, features: { extrasTown: { mode: 2, allowed: townAllowed, vipRequired: false } } },
        isFeatureAllowed: (k: string) => (k === 'extrasTown' ? townAllowed : true),
        isFeatureVipLocked: () => false,
        featureRequiredVipLevel: () => 0,
        save: (next: any) => { savedSettings = next; },
        applyPreset: (preset: string) => ({ ...defaultExtrasSettings(), preset, patrolSpots: [] }),
      };
      const cfg = initialAutoPlayConfig();
      const tabs = new AutoPlayHnmoTabs({
        config: () => cfg,
        selectedSkills: () => [-1, -1, -1, -1, -1, -1],
        extras,
        prefs,
        mapName: () => 'Lorencia',
      });
      const host = document.createElement('div');
      const panel = document.createElement('div');
      panel.id = 'panel';
      host.append(panel);
      document.body.append(host);
      tabs.mount(host);
      return { tabs, prefs, sent, host, extras };
    };

    const click = (host: HTMLElement, sel: string) => {
      const el = host.querySelector(sel) as HTMLElement | null;
      if (!el) throw new Error(`Missing element: ${sel}; tabs=${[...host.querySelectorAll('[data-ap-tab]')].map(e => `${e.getAttribute('data-ap-tab')}:${e.getAttribute('aria-selected')}`).join(',')}`);
      el.click();
    };

    // Case 1 & 2: reply without town field -> Save has no town field; touching town row -> Save sends it.
    const s1 = makeSetup();
    s1.prefs.handlePacket(makeReply({ ok: true, retreatBelowHpPercent: 25, returnAfterDeath: true, autoStopMinutes: 60, jewelsToVault: true, useSdPotion: true }));
    click(s1.host, '#hnmo-ap-save');
    const case1HasTown = 'townTripForPotionsAndRepair' in s1.sent[0];
    click(s1.host, '[data-ap-tab="3"]');
    click(s1.host, '#uap-town-trip');
    click(s1.host, '#hnmo-ap-save');
    const case2Town = s1.sent[1].townTripForPotionsAndRepair;

    // Case 3 & 4: six saved on server with empty browser -> Save sends same six; second reply changes nothing.
    const s2 = makeSetup();
    s2.prefs.handlePacket(makeReply({
      ok: true, retreatBelowHpPercent: 35, returnAfterDeath: true, townTripForPotionsAndRepair: true,
      autoStopMinutes: 120, jewelsToVault: true, useSdPotion: true,
    }));
    click(s2.host, '#hnmo-ap-save');
    const case3Sent = s2.sent[0];
    s2.prefs.handlePacket(makeReply({
      ok: true, retreatBelowHpPercent: 5, returnAfterDeath: false, townTripForPotionsAndRepair: false,
      autoStopMinutes: 10, jewelsToVault: false, useSdPotion: false,
    }));
    const case4RetreatAfterSecondReply = s2.tabs.currentDraft().retreatHpPercent;

    // Case 5: edit + save before first reply -> edit stays, nothing sent until first reply, then flushed once.
    const s3 = makeSetup();
    click(s3.host, '[data-ap-tab="3"]');
    click(s3.host, '#uap-town-trip');
    click(s3.host, '#hnmo-ap-save');
    const case5SentBeforeReply = s3.sent.length;
    s3.prefs.handlePacket(makeReply({
      ok: true, retreatBelowHpPercent: 40, returnAfterDeath: true, townTripForPotionsAndRepair: false,
      autoStopMinutes: 90, jewelsToVault: true, useSdPotion: false,
    }));
    const case5SentAfterReply = s3.sent.length;
    const case5Flushed = s3.sent[0];

    return { case1HasTown, case2Town, case3Sent, case4RetreatAfterSecondReply, case5SentBeforeReply, case5SentAfterReply, case5Flushed };
  });

  expect(res.case1HasTown).toBe(false);
  expect(res.case2Town).toBe(true);
  expect(res.case3Sent).toEqual({
    retreatBelowHpPercent: 35,
    returnAfterDeath: true,
    townTripForPotionsAndRepair: true,
    autoStopMinutes: 120,
    jewelsToVault: true,
    useSdPotion: true,
  });
  expect(res.case4RetreatAfterSecondReply).toBe(35);
  expect(res.case5SentBeforeReply).toBe(0);
  expect(res.case5SentAfterReply).toBe(1);
  expect(res.case5Flushed.townTripForPotionsAndRepair).toBe(true);
  expect(res.case5Flushed.retreatBelowHpPercent).toBe(40);
});
