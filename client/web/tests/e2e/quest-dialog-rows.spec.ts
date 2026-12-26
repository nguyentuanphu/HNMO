// The class change dialogs (npc_quest.rml): the texts wrap at the width of the window, with every font. The desktop used
// to cut the end of long answers and drew rows of 37 letters, which a wide font puts beside the window.
// No server: the window is opened on a quest log made here.
import { test, expect } from '@playwright/test';

type Win = Window & { __quests: { log: Log | null; npcQuest: { view: { open(): Promise<void> }; sync(): void } } };
interface Log { showDialogText(index: number): void; dialogAnswers(): string[]; dialogText(): string; legacyState(index: number): number }

// With a quest in progress (ING) the answers stand under the message in the same band, else below the divider.
const PHONE = { width: 844, height: 390 }, UPRIGHT = { width: 390, height: 844 };
for (const [font, state, language, size] of [
  ['usual', 'open', 'en'], ['wide', 'open', 'en'], ['usual', 'in progress', 'en'], ['wide', 'in progress', 'en'],
  ['usual', 'open', 'vi', PHONE], ['usual', 'in progress', 'vi', PHONE], ['usual', 'in progress', 'vi', UPRIGHT],
] as [string, string, string, typeof PHONE?][]) test(`the texts of the class change dialogs show whole inside the window, ${font} font, quest ${state}, ${language}${size ? ` ${size.width} wide` : ''}`, async ({ page }) => {
  if (size) await page.setViewportSize(size);
  await page.goto('/index.html');
  await page.evaluate(async (next) => (await import('/js/i18n.js' as string)).setLanguage(next), language);
  await page.evaluate(async () => {
    const { QuestWindows } = await import('/js/ui/questWindows.js' as string) as { QuestWindows: new (options: unknown) => Win['__quests'] };
    const hero = { baseClass: 1, characterClass: 1, level: 400, money: 0, bagItems: () => [] };
    const w = window as unknown as Win;
    w.__quests = new QuestWindows({ connection: { onPacket: () => () => undefined, send: () => undefined }, hero });
  });
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__quests.log !== null), { timeout: 60_000 }).toBe(true);

  // Every page of the dialogs, so also the ones whose answers are longest.
  const pages = await page.evaluate(async ([wide, ing]) => {
    const { localText } = await import('/js/i18n.js' as string) as { localText(text: string): string };
    const { LEGACY_DIALOGS } = await import('/js/game/legacyQuestDialog.generated.js' as string) as { LEGACY_DIALOGS: Record<number, unknown> };
    const w = window as unknown as Win;
    if (ing) w.__quests.log!.legacyState = () => 1;
    await w.__quests.npcQuest.view.open();
    const root = document.querySelector('.rml-npc_quest')!.shadowRoot!;
    // About as wide as the desktop's own font.
    if (wide) (root.querySelector('#nq_dialogue') as HTMLElement).style.letterSpacing = '0.07em';
    const box = (element: Element) => { const range = document.createRange(); range.selectNodeContents(element); return range; };
    const found: { index: number; wanted: string[]; shown: string[]; rows: number[]; outside: number; message: string; wantedMessage: string; over: boolean }[] = [];
    for (const index of Object.keys(LEGACY_DIALOGS).map(Number)) {
      w.__quests.log!.showDialogText(index);
      w.__quests.npcQuest.sync();
      await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))); // the dictionary's turn
      const panel = root.querySelector('#content_root')!.getBoundingClientRect();
      const answers = [...root.querySelectorAll('.nq-answer-row')] as HTMLElement[];
      const message = root.querySelector('.nq-message-line') as HTMLElement;
      const outside = [message, ...answers].filter((row) => {
        const { left, right } = box(row).getBoundingClientRect();
        return left < panel.left || right > panel.right;
      }).length;
      const text = box(ing ? root.querySelector('#nq_dialogue')! : message).getBoundingClientRect();
      const over = text.top < root.querySelector('.nq-quest-title')!.getBoundingClientRect().top || text.bottom > root.querySelector('.nq-divider-dialogue')!.getBoundingClientRect().bottom;
      found.push({
        index, outside, wanted: w.__quests.log!.dialogAnswers().map(localText),
        shown: answers.map((row) => row.textContent ?? ''), rows: answers.map((row) => new Set([...box(row).getClientRects()].map(({ top }) => Math.round(top))).size),
        message: message.textContent ?? '', wantedMessage: localText(w.__quests.log!.dialogText()), over,
      });
    }
    return found;
  }, [font === 'wide', state === 'in progress']);
  const words = (text: string) => text.split(/\s+/).join(' ').trim();
  expect(pages.length).toBeGreaterThan(100);
  for (const { index, wanted, shown, outside, message, wantedMessage, over } of pages) {
    expect(words(message), `page ${index}`).toBe(words(wantedMessage));
    expect(over, `page ${index}: the text over the title or the divider`).toBe(false);
    expect(shown.map(words), `page ${index}`).toEqual(wanted.map(words));
    expect(outside, `page ${index}: texts beside the window`).toBe(0);
  }
  if (font === 'wide') expect(pages.filter(({ rows }) => rows.includes(2)).length, 'pages with an answer of two rows').toBeGreaterThan(0);
  expect(Math.max(...pages.flatMap(({ rows }) => rows))).toBeLessThanOrEqual(3);

  // What the quest asks for: a long name goes on in a second line, inside its row beside the item's picture.
  if (state === 'in progress') {
    const rows = await page.evaluate(async () => {
      const quests = (window as unknown as { __quests: { log: { currQuestIndex: number; legacyClass: number }; npcQuest: { sync(): void } } }).__quests;
      const root = document.querySelector('.rml-npc_quest')!.shadowRoot!;
      const found: { text: string; inside: boolean }[] = [];
      for (let quest = 0; quest < 7; quest++) for (let heroClass = 0; heroClass < 7; heroClass++) {
        quests.log.currQuestIndex = quest; quests.log.legacyClass = heroClass; quests.npcQuest.sync();
        await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
        const panel = root.querySelector('#content_root')!.getBoundingClientRect();
        const end = root.querySelector('.nq-divider:not(.nq-divider-dialogue)')!.getBoundingClientRect();
        for (const row of root.querySelectorAll('.nq-condition-row')) {
          const range = document.createRange(); range.selectNodeContents(row.firstElementChild!);
          const text = range.getBoundingClientRect(), box = row.getBoundingClientRect();
          found.push({ text: row.textContent ?? '', inside: text.right <= panel.right && text.top >= box.top - 1 && text.bottom <= box.bottom + 1 && text.bottom <= end.top + end.height / 2 });
        }
      }
      quests.log.currQuestIndex = 0; quests.npcQuest.sync();
      return found;
    });
    expect(rows.length).toBeGreaterThan(20);
    expect(rows.filter(({ inside }) => !inside)).toEqual([]);
  }
  const long = pages.reduce((a, b) => (b.wantedMessage.length > a.wantedMessage.length ? b : a));
  await page.evaluate((index) => { const q = (window as unknown as Win).__quests; q.log!.showDialogText(index); q.npcQuest.sync(); }, long.index);
  if (process.env.PICTURES) await page.locator('.rml-npc_quest #content_root').screenshot({ path: `${process.env.PICTURES}/quest-dialog-rows-${font}-${state.replace(' ', '-')}.png` });
});

// A phone held sideways: the whole window at once would have letters of 8.5 pixels.
test.describe('on a phone held sideways', () => {
  test.use({ viewport: PHONE, hasTouch: true, isMobile: true });
  for (const state of ['open', 'in progress']) test(`the class change dialogs are readable and scroll, quest ${state}`, async ({ page }) => {
    await page.goto('/index.html');
    const found = await page.evaluate(async (ing) => {
      await (await import('/js/i18n.js' as string)).setLanguage('vi');
      const { QuestWindows } = await import('/js/ui/questWindows.js' as string);
      const { LEGACY_DIALOGS } = await import('/js/game/legacyQuestDialog.generated.js' as string);
      const hero = { baseClass: 1, characterClass: 1, level: 400, money: 0, bagItems: () => [] };
      const q = new QuestWindows({ connection: { onPacket: () => () => undefined, send: () => undefined }, hero });
      while (!q.log) await new Promise((done) => setTimeout(done, 100));
      q.log.legacyState = () => (ing ? 1 : 0);
      if (ing) q.log.currQuestIndex = 4;
      await q.npcQuest.view.open();
      const root = document.querySelector('.rml-npc_quest')!.shadowRoot!;
      const box = (selector: string) => root.querySelector(selector)!.getBoundingClientRect();
      q.log.showDialogText(1); q.npcQuest.sync();
      await new Promise((done) => requestAnimationFrame(done));
      await document.fonts.ready;
      const wrong: string[] = [];
      let scrolling = 0;
      for (const page of Object.keys(LEGACY_DIALOGS).map(Number)) {
        q.log.showDialogText(page); q.npcQuest.sync();
        await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
        const say = (what: string) => wrong.push(`page ${page}: ${what}`);
        const parts = [...root.querySelectorAll<HTMLElement>('#title, .nq-quest-title, .nq-message-line, .nq-answers, #conditions_anchor')].filter((part) => part.offsetWidth);
        for (const part of parts) {
          const size = parseFloat(getComputedStyle(part).fontSize) * part.getBoundingClientRect().width / part.offsetWidth;
          if (size < 11.9) say(`${part.id || part.className} ${size.toFixed(1)}px`);
          if (part.scrollWidth > part.clientWidth + 1) say(`${part.id || part.className} wider than its band`);
        }
        const message = root.querySelector('.nq-message-line')!, answers = root.querySelector('.nq-answers')!;
        if (message.scrollTop) say('does not start at its first line');
        if (box('.nq-quest-title').bottom > box('.nq-message-line').top + 1) say('title over the message');
        if (box('.nq-message-line').bottom > box('.nq-answers').top + 1) say('message over the answers');
        if (box(ing ? '.nq-answers' : '.nq-message-line').bottom > box('.nq-divider-dialogue').bottom) say('over the divider');
        if (box('.nq-answers').bottom > box(ing ? '.nq-divider-dialogue' : '#btn_exit').bottom) say('answers too low');
        if (message.clientHeight < 45 && message.scrollHeight > message.clientHeight + 1) say(`message only ${message.clientHeight} high`);
        // A line cut in half looks like a fault: whole lines, and the game's arrow where the text goes on.
        for (const part of parts.filter((one) => one.matches('.nq-message-line, .nq-answers, #conditions_anchor') && one.scrollHeight > one.clientHeight + 1)) {
          const rows = part.clientHeight / parseFloat(getComputedStyle(part).lineHeight);
          if (Math.abs(rows - Math.round(rows)) > 0.05) say(`${part.id || part.className} shows ${rows.toFixed(2)} lines`);
          const end = part.getBoundingClientRect().bottom;
          if (![...root.querySelectorAll('.nq-more-down:not(.hidden)')].some((arrow) => arrow.getBoundingClientRect().height > 8 && Math.abs(arrow.getBoundingClientRect().bottom - end) < 3)) say(`${part.id || part.className} has no arrow`);
        }
        if (message.scrollHeight > message.clientHeight + 1) { scrolling++; message.scrollTop = 9999; if (!message.scrollTop) say('message does not scroll'); }
        if (answers.scrollHeight > answers.clientHeight + 1) { answers.scrollTop = 9999; if (!answers.scrollTop) say('answers do not scroll'); }
      }
      // The arrow leads to the last line and goes away there.
      const longest = Object.keys(LEGACY_DIALOGS).map(Number).reduce((a, b) => { q.log.showDialogText(a); const one = q.log.dialogText().length; q.log.showDialogText(b); return q.log.dialogText().length > one ? b : a; });
      q.log.showDialogText(longest); q.npcQuest.sync();
      const text = root.querySelector('.nq-message-line')!;
      const down = [...root.querySelectorAll<HTMLElement>('.nq-more-down')].find((arrow) => Math.abs(arrow.getBoundingClientRect().bottom - text.getBoundingClientRect().bottom) < 3 && !arrow.classList.contains('hidden'));
      for (let press = 0; press < 20 && down && !down.classList.contains('hidden'); press++) { down.click(); await new Promise((done) => setTimeout(done, 500)); }
      if (!down?.classList.contains('hidden') || text.scrollTop + text.clientHeight < text.scrollHeight - 2) wrong.push('the arrow does not lead to the last line');
      return { wrong, scrolling };
    }, state === 'in progress');
    expect(found.wrong).toEqual([]);
    expect(found.scrolling).toBeGreaterThan(0);
  });
});

// "My quest": a long summary with what the quest asks for and gives had more rows than its box, and the last ones were hidden.
for (const size of [PHONE, { width: 1366, height: 768 }]) test(`every row of a quest's summary and rewards can be reached, ${size.width} wide`, async ({ page }) => {
  await page.setViewportSize(size);
  await page.goto('/index.html');
  const found = await page.evaluate(async () => {
    const { QuestWindows } = await import('/js/ui/questWindows.js' as string);
    const hero = { name: 'Hero', baseClass: 1, characterClass: 1, level: 400, money: 0, bagItems: () => [] };
    const q = new QuestWindows({ connection: { onPacket: () => () => undefined, send: () => undefined }, message: () => undefined, hero });
    while (!q.log) await new Promise((done) => setTimeout(done, 100));
    const WELCOME = 65554, REWARDS = 9; // the longest summary
    q.log.current.splice(0, 99, WELCOME);
    q.log.isRequestRewardStep = () => true;
    q.log.requestRewardRows = () => ({ rows: Array.from({ length: REWARDS }, (_, i) => ({ text: `Reward ${i + 1}`, style: 'reward', item: null })), complete: false });
    q.toggleMyQuest();
    while (!q.isMyQuestOpen) await new Promise((done) => setTimeout(done, 50));
    await document.fonts.ready;
    q.myQuest.selectQuest(WELCOME); q.myQuest.rewardChanged();
    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
    const root = document.querySelector('.rml-my_quest_info')!.shadowRoot!;
    const box = root.querySelector('.quest-contents')!, down = [...root.querySelectorAll<HTMLElement>('.nq-more-down')].pop()!; // the first is the quest list's
    const first = { scrolls: box.scrollHeight > box.clientHeight + 1, arrow: !down.classList.contains('hidden'), rows: box.getBoundingClientRect().height / box.firstElementChild!.getBoundingClientRect().height };
    for (let press = 0; press < 9 && !down.classList.contains('hidden'); press++) { down.click(); await new Promise((done) => setTimeout(done, 500)); }
    const last = [...root.querySelectorAll('.quest-content-row')].pop()!;
    return { ...first, last: last.textContent, reached: last.getBoundingClientRect().bottom <= box.getBoundingClientRect().bottom + 2, aboveButtons: box.getBoundingClientRect().bottom <= root.querySelector('#btn_exit')!.getBoundingClientRect().top + 1 };
  });
  expect(found).toMatchObject({ scrolls: true, arrow: true, last: 'Reward 9', reached: true, aboveButtons: true });
  expect(Math.abs(found.rows - Math.round(found.rows))).toBeLessThan(0.1);
  if (process.env.PICTURES) await page.locator('.rml-my_quest_info #panel').screenshot({ path: `${process.env.PICTURES}/my-quest-${size.width}.png` });
});

// The other quest windows on a phone held sideways: letters of 12 pixels, whole rows, nothing over the frame, the divider or the buttons.
test.describe('the other quest windows on a phone', () => {
  test.use({ viewport: PHONE, hasTouch: true, isMobile: true });
  for (const lang of ['en', 'vi']) test(`quest talk, quest progress and "My quest" can be read on a phone (${lang})`, async ({ page }) => {
  await page.goto('/index.html');
  const faults = await page.evaluate(async (language) => {
    const i18n = await import('/js/i18n.js' as string);
    await i18n.setLanguage(language);
    const { QuestWindows } = await import('/js/ui/questWindows.js' as string);
    const hero = { name: 'Hero', baseClass: 1, characterClass: 1, level: 400, money: 0, bagItems: () => [] };
    const q = new QuestWindows({ connection: { onPacket: () => () => undefined, send: () => undefined }, message: () => undefined, hero });
    while (!q.log) await new Promise((done) => setTimeout(done, 100));
    const LONG = language === 'vi' ? 'Tiêu diệt quái vật trong Tháp Thất Lạc và mang về Cuộn giấy của Hoàng đế ' : 'Destroy the monsters of the Lost Tower and bring back the Scroll of the Emperor ';
    const QUEST = 65554, faults: string[] = [];
    q.log.subject = () => (language === 'vi' ? 'Dẹp yên Tháp Thất Lạc! (Lặp lại được)' : 'Ubaid Devilfairies Elimination Order (Repeatable)');
    q.log.npcWords = q.log.summary = () => LONG.repeat(6);
    q.log.playerWords = () => LONG.repeat(2);
    q.log.answer = (_: number, i: number) => (i < 3 ? LONG : undefined);
    q.log.npcName = () => 'Elf Soldier';
    q.log.requestRewardRows = () => ({ rows: Array.from({ length: 9 }, () => ({ text: LONG, style: 'reward', item: null })), complete: true });
    const frames = () => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
    const check = (where: string, root: ShadowRoot, texts: string, below: string) => {
      const panel = root.querySelector('#panel')!.getBoundingClientRect(), end = root.querySelector(below)!.getBoundingClientRect().top;
      const found = [...root.querySelectorAll<HTMLElement>(texts)].filter((e) => e.offsetWidth);
      if (!found.length) faults.push(`${where}: no text`);
      for (const element of found) {
        const box = element.closest('.scrolls')?.getBoundingClientRect(), range = document.createRange();
        range.selectNodeContents(element);
        if (parseFloat(getComputedStyle(element).fontSize) * element.getBoundingClientRect().width / element.offsetWidth < 11.9) faults.push(`${where}: small letters`);
        for (const line of range.getClientRects()) {
          if (box && (line.top >= box.bottom - 3 || line.bottom <= box.top + 3)) continue; // scrolled away
          if (line.right > panel.right - 6 || line.left < panel.left + 6) faults.push(`${where}: over the frame`);
          if (line.bottom > end + 7) faults.push(`${where}: over what is below, ${Math.round(line.bottom - end)}`);
          if (box && line.bottom > box.bottom + 3) faults.push(`${where}: half a row`);
        }
      }
    };
    const rootOf = (name: string) => document.querySelector(`.rml-${name}`)!.shadowRoot!;
    await q.showProgress(QUEST, false);
    await document.fonts.ready;
    q.progress.setContents(QUEST);
    await frames();
    const progress = rootOf('quest_progress');
    check('quest name', progress, '.qp-npc-name', '.qp-npc-lines');
    if (progress.querySelector('.qp-subject')!.getBoundingClientRect().bottom > progress.querySelector('.qp-npc-name')!.getBoundingClientRect().top + 2) faults.push('the quest name covers the NPC name');
    for (let page = 0; page < 20 && q.progress.lower === 0; page++) { check('talk', progress, '.qp-line', '.qp-divider'); q.progress.view.model.questprogress_next_page(); }
    await frames();
    check('answers', progress, '.qp-player-words, .qp-answer-row', '#btn_exit');
    q.log.answer = () => undefined;
    q.progress.setContents(QUEST);
    await frames();
    check('rewards', progress, '.qp-reward-row', '#btn_complete');
    q.hide(q.progress);
    q.log.current.splice(0, 99, ...Array.from({ length: 9 }, (_, i) => QUEST + i));
    await q.toggleMyQuest();
    while (!q.isMyQuestOpen) await new Promise((done) => setTimeout(done, 50));
    q.myQuest.selectQuest(QUEST);
    await frames();
    const mine = rootOf('my_quest_info');
    check('quest list', mine, '.quest-row', '.quest-divider');
    check('summary', mine, '.quest-content-row', '#btn_exit');
    if (mine.querySelectorAll('.nq-more-down:not(.hidden)').length !== 2) faults.push('an arrow is missing');
    return [...new Set(faults)];
  }, lang);
  expect(faults).toEqual([]);
});
});
