// Functional tests for web coverage items 189, 211, 218, and 232 (AutoPlayHnmoTabs + AutoPlayExtras):
// - 189: autoPlayHnmoTabs.ts :: bindEvents
// - 211: autoPlayExtras.ts :: stepTrip
// - 218: autoPlayHnmoTabs.ts :: renderCombatSection
// - 232: autoPlayHnmoTabs.ts :: renderLootSection
import { test, expect } from '@playwright/test';

test('189, 211, 218, 232: AutoPlayHnmoTabs buttons update config/presets and trigger stepTrip', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    const load = (file: string) => import(`/js/${file}.js`);
    const { AutoPlayExtras } = await load('game/autoPlayExtras');
    const { AutoPlayHnmoTabs } = await load('ui/autoPlayHnmoTabs');

    let map = 2;
    let cell = { x: 100, y: 100 };
    let shopOpen = false;
    let bag: [number, { group: number; number: number }][] = [[0, { group: 0, number: 0 }]];
    let bought = 0;
    let sold = 0;
    const says: string[] = [];
    const messages: string[] = [];
    let autoPickCalled = 0;
    let goTownCalled = 0;
    let toggleCalled = 0;

    const world = {
      active: () => false,
      start: () => undefined,
      stop: () => undefined,
      hero: () => ({ dead: false, isWalking: false, cell, level: 400 }),
      mapNumber: () => map,
      mapWarpName: () => 'arena',
      say: (t: string) => says.push(t),
      walkTo: (c: { x: number; y: number }) => { cell = c; return true; },
      npcs: () => [{ monsterNumber: 253, cell: { x: 127, y: 88 } }],
      talkTo: () => { shopOpen = true; },
      shopOpen: () => shopOpen,
      shopItems: () => new Map([[0, { group: 14, number: 3 }]]),
      buy: () => { bought++; },
      sell: () => { sold++; bag = []; return true; },
      selling: () => false,
      closeShop: () => { shopOpen = false; },
      bagItems: () => bag,
      bagFull: () => false,
      healingPotions: () => bought,
      isHealingPotion: (i: { group: number; number: number }) => i.group === 14 && i.number === 3,
      isKeeper: () => false,
      message: (m: string) => messages.push(m),
    };

    const extras = new AutoPlayExtras('TestHero', world);
    extras.setPolicy(JSON.stringify({
      enabled: true,
      isVip: true,
      vipLevel: 2,
      features: {
        presetsStats: { mode: 2, allowed: true, vipRequired: false },
        autoPickSkills: { mode: 2, allowed: true, vipRequired: false },
        extrasTown: { mode: 2, allowed: true, vipRequired: false },
      },
    }));
    extras.settings.sellJunk = true;
    extras.settings.potionsToBuy = 1;

    const cfg = {
      huntingRange: 3,
      obtainingRange: 4,
      longRangeCounterAttack: false,
      repairItem: false,
      pickAllItems: false,
      pickSelectItems: false,
      pickJewel: false,
      pickZen: false,
      pickExcellent: false,
      pickAncient: false,
      pickExtraItems: true,
      extraItems: [] as string[],
      darkRavenMode: 0,
      skillIds: [0, 0, 0],
      skillConditions: [0, 0, 0],
      skillDelays: [0, 0, 0],
      buffIds: [0, 0, 0],
    };

    const tabs = new AutoPlayHnmoTabs({
      extras,
      config: () => cfg,
      isActive: () => false,
      onToggleActive: () => { toggleCalled++; },
      onAutoPickSkills: () => { autoPickCalled++; },
      onGoToTown: () => { goTownCalled++; },
      onMessage: (m: string) => messages.push(m),
    });

    const hostEl = document.createElement('div');
    const panelEl = document.createElement('div');
    panelEl.id = 'panel';
    hostEl.append(panelEl);
    document.body.append(hostEl);
    tabs.mount(hostEl);
    // 218 + 189: Combat section controls (Tab 0)
    (hostEl.querySelector('[data-cfg-step="hunting:1"]') as HTMLButtonElement).click();
    (hostEl.querySelector('[data-cfg-toggle="longRangeCounterAttack"]') as HTMLElement).click();
    (hostEl.querySelector('#uap-autopick-skills') as HTMLButtonElement).click();
    (hostEl.querySelector('#uap-quick-toggle') as HTMLButtonElement).click();

    // Presets tab (Tab 4)
    (hostEl.querySelector('[data-ap-tab="4"]') as HTMLButtonElement).click();
    (hostEl.querySelector('[data-uap-preset="bossHunt"]') as HTMLButtonElement).click();

    // 232 + 189: Loot section controls (Tab 2)
    (hostEl.querySelector('[data-ap-tab="2"]') as HTMLButtonElement).click();
    (hostEl.querySelector('[data-cfg-step="obtaining:1"]') as HTMLButtonElement).click();
    (hostEl.querySelector('[data-cfg-toggle="repairItem"]') as HTMLElement).click();
    (hostEl.querySelector('[data-cfg-pick="all"]') as HTMLButtonElement).click();
    const extraInput = hostEl.querySelector('#hnmo-extra-item-input') as HTMLInputElement;
    extraInput.value = 'Jewel of Chaos';
    extraInput.dispatchEvent(new Event('input'));
    (hostEl.querySelector('#hnmo-extra-add') as HTMLButtonElement).click();
    const afterAdd = [...cfg.extraItems];
    (hostEl.querySelector('[data-cfg-del-item="0"]') as HTMLButtonElement).click();

    // 211: Trigger town trip via button click (Tab 3) & step through stepTrip
    (hostEl.querySelector('[data-ap-tab="3"]') as HTMLButtonElement).click();
    (hostEl.querySelector('#uap-go-town') as HTMLButtonElement).click();
    extras.update(16_000); // warpToTown -> /move lorencia
    map = 0;
    extras.update(17_000); // warpToTown -> walkToSeller
    extras.update(20_000); // walkToSeller -> arrives
    extras.update(21_000); // -> talk
    extras.update(25_000); // talk -> shopOpen = true
    extras.update(26_000); // -> sell
    extras.update(27_000); // sells junk
    extras.update(28_000); // -> buy
    extras.update(29_000); // buys potion

    return {
      huntingRange: cfg.huntingRange,
      obtainingRange: cfg.obtainingRange,
      longRangeCounterAttack: cfg.longRangeCounterAttack,
      repairItem: cfg.repairItem,
      pickAllItems: cfg.pickAllItems,
      pickSelectItems: cfg.pickSelectItems,
      afterAdd,
      afterDel: cfg.extraItems,
      preset: extras.settings.preset,
      autoPickCalled,
      goTownCalled,
      toggleCalled,
      says,
      sold,
      bought,
    };
  });

  expect(result.huntingRange).toBe(4);
  expect(result.obtainingRange).toBe(5);
  expect(result.longRangeCounterAttack).toBe(true);
  expect(result.repairItem).toBe(true);
  expect(result.pickAllItems).toBe(true);
  expect(result.pickSelectItems).toBe(false);
  expect(result.afterAdd).toEqual(['Jewel of Chaos']);
  expect(result.afterDel).toEqual([]);
  expect(result.preset).toBe('bossHunt');
  expect(result.autoPickCalled).toBe(1);
  expect(result.goTownCalled).toBe(1);
  expect(result.toggleCalled).toBe(1);
  expect(result.says).toContain('/move lorencia');
  expect(result.sold).toBe(1);
  expect(result.bought).toBe(1);
});
