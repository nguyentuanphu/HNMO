// The class change dialogs (npc_quest.rml): an answer which is too long for one row of the window goes on in a second
// row, as on the desktop (ShowDialogText, NUM_LINE_DA). The desktop used to cut its end, the web let it run out.
// No server: the window is opened on a quest log made here.
import { test, expect } from '@playwright/test';

type Win = Window & { __quests: { log: Log | null; npcQuest: { view: { open(): Promise<void> }; sync(): void } } };
interface Log { showDialogText(index: number): void; dialogAnswers(): string[] }

test('a long answer of a class change dialog shows whole, in two rows inside the window', async ({ page }) => {
  await page.goto('/index.html');
  await page.evaluate(async () => {
    const { QuestWindows } = await import('/js/ui/questWindows.js' as string) as { QuestWindows: new (options: unknown) => Win['__quests'] };
    const hero = { baseClass: 1, characterClass: 1, level: 400, money: 0, bagItems: () => [] };
    const w = window as unknown as Win;
    w.__quests = new QuestWindows({ connection: { onPacket: () => () => undefined, send: () => undefined }, hero });
  });
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__quests.log !== null), { timeout: 60_000 }).toBe(true);

  // Every page of the dialogs, so also the ones whose answers are longest.
  const pages = await page.evaluate(async () => {
    const { LEGACY_DIALOGS } = await import('/js/game/legacyQuestDialog.generated.js' as string) as { LEGACY_DIALOGS: Record<number, unknown> };
    const w = window as unknown as Win;
    await w.__quests.npcQuest.view.open();
    const root = document.querySelector('.rml-npc_quest')!.shadowRoot!;
    const found: { index: number; wanted: string[]; shown: string[]; rows: number[]; outside: number }[] = [];
    for (const index of Object.keys(LEGACY_DIALOGS).map(Number)) {
      w.__quests.log!.showDialogText(index);
      w.__quests.npcQuest.sync();
      const panel = root.querySelector('#content_root')!.getBoundingClientRect();
      const answers = [...root.querySelectorAll('.nq-answer-row')] as HTMLElement[];
      const outside = answers.filter((row) => {
        const range = document.createRange();
        range.selectNodeContents(row);
        const box = range.getBoundingClientRect();
        return box.left < panel.left || box.right > panel.right;
      }).length;
      found.push({
        index, outside, wanted: w.__quests.log!.dialogAnswers(),
        shown: answers.map((row) => row.textContent ?? ''), rows: answers.map((row) => (row.textContent ?? '').split('\n').length),
      });
    }
    return found;
  });
  const words = (text: string) => text.split(/\s+/).join(' ').trim();
  expect(pages.length).toBeGreaterThan(100);
  for (const { index, wanted, shown, outside } of pages) {
    expect(shown.map(words), `page ${index}`).toEqual(wanted.map(words));
    expect(outside, `page ${index}: answers beside the window`).toBe(0);
  }
  expect(pages.filter(({ rows }) => rows.includes(2)).length, 'pages with an answer of two rows').toBeGreaterThan(3);
  expect(Math.max(...pages.flatMap(({ rows }) => rows))).toBe(2);
  const long = pages.find(({ rows }) => rows.includes(2))!;
  await page.evaluate((index) => { const q = (window as unknown as Win).__quests; q.log!.showDialogText(index); q.npcQuest.sync(); }, long.index);
  if (process.env.PICTURES) await page.locator('.rml-npc_quest #content_root').screenshot({ path: `${process.env.PICTURES}/quest-dialog-rows.png` });
});
