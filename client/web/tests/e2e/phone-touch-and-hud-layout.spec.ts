import { expect, test } from '@playwright/test';

for (const vp of [
  { width: 844, height: 390 },
  { width: 740, height: 360 },
]) {
  test(`mobileHud layout (${vp.width}x${vp.height}): chat keyboard height, quest-to-pick gap >= 8px, fight buttons >= 40px`, async ({ page }) => {
    await page.setViewportSize(vp);
    await page.goto('/index.html');
    const result = await page.evaluate(async () => {
      const login = document.getElementById('login');
      if (login) login.hidden = true;
      localStorage.setItem('hnmo.mobileMiniMapOpen', '1');
      localStorage.setItem('hnmo.mobileChatOpen', '1');
      localStorage.setItem('hnmo.mobileButtonLayout', '1');
      localStorage.setItem('hnmo.mobileQuestFolded', '0');
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      const { MobileHud } = await import('/js/ui/mobileHud.js' as any);
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      const { Chat } = await import('/js/game/chat.js' as any);
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      const { installTouchControls } = await import('/js/ui/touchControls.js' as any);
      const chat = new Chat({ send: () => undefined });
      chat.add('Xin chào', 'system');
      installTouchControls({
        canvas: document.createElement('canvas'),
        zoom: () => undefined,
        rotate: () => undefined,
        cast: () => undefined,
        fight: () => true,
      });
      const hud = new MobileHud({
        stickMove: () => undefined,
        toggleAuto: () => undefined,
        openSettings: () => undefined,
        toggleMap: () => undefined,
        openFullMap: () => undefined,
        toggleChat: () => undefined,
        openMenu: () => undefined,
        openMacro: () => undefined,
        cycleTarget: () => null,
        pickNearest: () => undefined,
        openInventory: () => undefined,
        openCharacter: () => undefined,
        openParty: () => undefined,
        openGuild: () => undefined,
        openQuest: () => undefined,
        chat,
        hud: {
          hp: () => [100, 100],
          mp: () => [100, 100],
          sd: () => [50, 50],
          ag: () => [50, 50],
          exp: () => 0.5,
          level: () => 100,
          zen: () => 1000,
          mapName: () => 'Lorencia',
          coords: () => [125, 130],
        },
      });
      hud.setMode('modern');
      hud.setTouchDetected(true);
      hud.setInWorld(true);
      hud.update({
        heroName: 'ChiếnBinh',
        className: 'Dark Knight',
        classIndex: 1,
        level: 100,
        resets: 0,
        safeZone: false,
        fps: 60,
        batterySaver: false,
        wakeLock: false,
        hideOtherPlayers: false,
        autoPlayActive: false,
        hp: 100,
        maxHp: 100,
        mp: 100,
        maxMp: 100,
        sd: 50,
        maxSd: 50,
        ag: 50,
        maxAg: 50,
        expFraction: 0.5,
        expPercentText: '50.0%',
        mapNumber: 0,
        mapName: 'Lorencia',
        cell: { x: 125, y: 130 },
        buffs: [],
        partyDots: [],
        targetName: 'Budge Dragon',
        skillHotkeys: [{ hotkey: '1', selected: true, cooldown: 0, usable: true }],
        potionCounts: [10, 10, 10],
        quest: { title: 'Nhiệm vụ thử', progress: '0 / 10 Quái', done: false },
      });
      document.documentElement.style.setProperty('--hnmo-keyboard-inset', '180px');
      await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));

      const chatBox = document.querySelector<HTMLElement>('.mh-chat')!.getBoundingClientRect();
      const targetBar = document.querySelector<HTMLElement>('.mh-targetbar')!.getBoundingClientRect();
      const quest = document.getElementById('mobileQuestTracker')!.getBoundingClientRect();
      const pick = document.querySelector<HTMLElement>('.mh-arc.pick')!.getBoundingClientRect();
      const fightBtns = [...document.querySelectorAll<HTMLElement>('#touchFight button, .mh-arc')].filter((b) => getComputedStyle(b).display !== 'none');
      const minFight = fightBtns.reduce((m, b) => {
        const r = b.getBoundingClientRect();
        return Math.min(m, r.width, r.height);
      }, Infinity);

      return {
        chatTop: chatBox.top,
        chatBottom: chatBox.bottom,
        targetBottom: targetBar.bottom,
        questBottom: quest.bottom,
        pickTop: pick.top,
        minFight,
      };
    });

    expect(result.chatTop, JSON.stringify(result)).toBeGreaterThanOrEqual(0);
    expect(result.chatTop, JSON.stringify(result)).toBeGreaterThanOrEqual(result.targetBottom);
    expect(result.pickTop - result.questBottom, JSON.stringify(result)).toBeGreaterThanOrEqual(8);
    expect(result.minFight, JSON.stringify(result)).toBeGreaterThanOrEqual(40);
  });
}

test('touch on left half waits for pointerup for tap, activates joystick on drag without tap', async ({ page }) => {
  await page.setViewportSize({ width: 844, height: 390 });
  await page.goto('/index.html');
  const outcome = await page.evaluate(async () => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    const { MobileHud } = await import('/js/ui/mobileHud.js' as any);
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    const { Chat } = await import('/js/game/chat.js' as any);
    const chat = new Chat({ send: () => undefined });
    let stickMoves = 0;
    const hud = new MobileHud({
      stickMove: () => { stickMoves++; },
      toggleAuto: () => undefined,
      openSettings: () => undefined,
      toggleMap: () => undefined,
      openFullMap: () => undefined,
      toggleChat: () => undefined,
      openMenu: () => undefined,
      openMacro: () => undefined,
      cycleTarget: () => null,
      pickNearest: () => undefined,
      openInventory: () => undefined,
      openCharacter: () => undefined,
      openParty: () => undefined,
      openGuild: () => undefined,
      openQuest: () => undefined,
      chat,
      hud: { hp: () => [1, 1], mp: () => [1, 1], sd: () => [1, 1], ag: () => [1, 1], exp: () => 0, level: () => 1, zen: () => 0, mapName: () => '', coords: () => [0, 0] },
    });
    hud.setTouchDetected(true);
    hud.setInWorld(true);
    document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerId: 1, pointerType: 'touch', isPrimary: true, clientX: 180, clientY: 200 }));
    const movesAfterTapDown = stickMoves;
    document.body.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerId: 1, pointerType: 'touch', isPrimary: true, clientX: 182, clientY: 201 }));
    document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerId: 2, pointerType: 'touch', isPrimary: true, clientX: 180, clientY: 200 }));
    document.body.dispatchEvent(new PointerEvent('pointermove', { bubbles: true, pointerId: 2, pointerType: 'touch', isPrimary: true, clientX: 210, clientY: 200 }));
    const movesAfterDrag = stickMoves;
    document.body.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, pointerId: 2, pointerType: 'touch', isPrimary: true, clientX: 210, clientY: 200 }));
    return { movesAfterTapDown, movesAfterDrag };
  });

  expect(outcome.movesAfterTapDown).toBe(0);
  expect(outcome.movesAfterDrag).toBeGreaterThan(0);
});
