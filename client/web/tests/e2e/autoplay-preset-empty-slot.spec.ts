import { test, expect } from '@playwright/test';

test('preset button fills empty buff slot without replacing staged config or dropping unsaved changes', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason('s6')));
    await (await load('i18n')).setLanguage('en');

    const { AutoPlayHnmoTabs } = await load('ui/autoPlayHnmoTabs');
    const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
    const { defaultExtrasSettings } = await load('game/autoPlayExtras');

    const staged = initialAutoPlayConfig();
    staged.skills[0] = 41; // Twisting Slash set
    staged.buffs[0] = 0;   // Buff slot empty (like DK without buff)
    staged.extraItems = ['Harmony']; // Unsaved change in window

    let autoPickCalled = 0;
    let appliedRef: any = null;
    let appliedSnapshot: any = null;
    let fillCalled = 0;
    let savedCalled = 0;
    const messages: string[] = [];

    const extras = {
      settings: defaultExtrasSettings(),
      policy: { enabled: true, features: {} },
      isFeatureAllowed: () => true,
      isFeatureVipLocked: () => false,
      requiredVipLevel: () => 0,
      applyPreset: (preset: string) => ({ ...defaultExtrasSettings(), preset, patrolSpots: [] }),
    };

    const tabs = new AutoPlayHnmoTabs({
      config: () => staged,
      selectedSkills: () => [41, -1, -1, -1, -1, -1],
      features: { skill3: true, combo: true, pet: false, party: false, autoHeal: false, drainLife: false },
      extras,
      mapName: () => 'Lorencia',
      onFillEmptyPresetSlots: (cfg: any) => {
        fillCalled++;
        cfg.buffs[0] = 48; // Swell Life filled directly on staged config
      },
      onAutoPickSkills: () => {
        autoPickCalled++;
      },
      onApplyConfig: () => {
        appliedRef = staged;
        appliedSnapshot = {
          huntingRange: staged.huntingRange,
          buffs0: staged.buffs[0],
          extraItems: [...staged.extraItems],
        };
      },
      onSave: () => { savedCalled++; },
      onMessage: (m: string) => { messages.push(m); },
    });

    const host = document.createElement('div');
    const panel = document.createElement('div');
    panel.id = 'panel';
    host.appendChild(panel);
    document.body.appendChild(host);
    tabs.mount(host);
    (tabs as any).activeTab = 4; // Presets tab
    (tabs as any).render();

    const presetBtn = host.querySelector('[data-uap-preset="balanced"]') as HTMLButtonElement | null;
    if (!presetBtn) throw new Error('Solo preset button not found');
    presetBtn.click();

    return {
      autoPickCalled,
      fillCalled,
      savedCalled,
      sameRef: appliedRef === staged,
      stagedExtraItems: [...staged.extraItems],
      stagedBuff0: staged.buffs[0],
      stagedHuntRange: staged.huntingRange,
      appliedSnapshot,
      messages,
    };
  });

  expect(result.autoPickCalled).toBe(0);
  expect(result.fillCalled).toBe(1);
  expect(result.savedCalled).toBe(0);
  expect(result.sameRef).toBe(true);
  expect(result.stagedBuff0).toBe(48);
  expect(result.stagedExtraItems).toEqual(['Harmony']);
  expect(result.appliedSnapshot?.extraItems).toEqual(['Harmony']);
  expect(result.appliedSnapshot?.buffs0).toBe(48);
  expect(result.stagedHuntRange).toBeGreaterThan(0);
});

test('loot extra items rejects 13th item and long item name with helpful message', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason('s6')));
    await (await load('i18n')).setLanguage('en');

    const { AutoPlayHnmoTabs } = await load('ui/autoPlayHnmoTabs');
    const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
    const { defaultExtrasSettings } = await load('game/autoPlayExtras');

    const staged = initialAutoPlayConfig();
    staged.extraItems = ['Item1'];

    const extras = {
      settings: defaultExtrasSettings(),
      policy: { enabled: true, features: {} },
      isFeatureAllowed: () => true,
      isFeatureVipLocked: () => false,
      requiredVipLevel: () => 0,
      applyPreset: (preset: string) => ({ ...defaultExtrasSettings(), preset, patrolSpots: [] }),
    };

    const tabs = new AutoPlayHnmoTabs({
      config: () => staged,
      selectedSkills: () => [-1, -1, -1, -1, -1, -1],
      features: { skill3: true, combo: true, pet: false, party: false, autoHeal: false, drainLife: false },
      extras,
      mapName: () => 'Lorencia',
    });

    const host = document.createElement('div');
    const panel = document.createElement('div');
    panel.id = 'panel';
    host.appendChild(panel);
    document.body.appendChild(host);
    tabs.mount(host);
    (tabs as any).activeTab = 2; // Loot tab
    (tabs as any).render();

    const tryAdd = (name: string) => {
      const input = host.querySelector('#hnmo-extra-item-input') as HTMLInputElement;
      const addBtn = host.querySelector('#hnmo-extra-add') as HTMLButtonElement;
      input.value = name;
      addBtn.click();
      return (host.querySelector('#hnmo-extra-item-error') as HTMLElement | null)?.textContent ?? '';
    };

    const longNameErr = tryAdd('VeryLongItemNameExceedingLimit');
    const afterLongCount = staged.extraItems.length;

    staged.extraItems = Array.from({ length: 12 }, (_, i) => `It${i}`);
    (tabs as any).render();
    const thirteenthErr = tryAdd('Item13');
    const after13Count = staged.extraItems.length;

    return { longNameErr, afterLongCount, thirteenthErr, after13Count };
  });

  expect(result.longNameErr).toBe('Type a shorter part of the name, e.g. Harmony.');
  expect(result.afterLongCount).toBe(1);
  expect(result.thirteenthErr).toBe('Maximum 12 extra items reached.');
  expect(result.after13Count).toBe(12);
});
