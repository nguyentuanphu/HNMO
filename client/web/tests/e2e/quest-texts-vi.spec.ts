// The quest windows cut their texts into lines themselves. The text is translated before it is cut: a line alone has no
// translation, so a long dialog stayed English in Vietnamese.
import { expect, test } from '@playwright/test';

test('the class change dialogs are cut into lines in Vietnamese, and fit their windows', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const i18n = await load('i18n');
    const { LEGACY_DIALOGS } = await load('game/legacyQuestDialog.generated');
    const { divideStringByPixel } = await load('game/questData');
    const texts = [...new Set((Object.values(LEGACY_DIALOGS) as { text: string }[]).map((dialog) => dialog.text).filter(Boolean))];
    await i18n.setLanguage('en');
    const english = divideStringByPixel(texts[0], 140, 15, false).join(' ');
    await i18n.setLanguage('vi');
    const same: string[] = [], long: string[] = [];
    for (const text of texts) {
      const lines: string[] = divideStringByPixel(text, 140, 99, false);
      if (/[A-Za-z]{3}/.test(text) && lines.join(' ') === text) same.push(text);
      if (lines.length > 15) long.push(`${lines.length}: ${text}`); // the windows show 15 lines
    }
    return { english: english === texts[0], same, long, count: texts.length };
  });
  expect(result.english).toBe(true);
  expect(result.count).toBeGreaterThan(100);
  expect(result.same).toEqual([]);
  expect(result.long).toEqual([]);
});

test('what an NPC says before a quest is chosen is whole in Vietnamese', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const vietnamese = (await (await fetch('/data/Local/QuestWords_vi.json')).json()) as Record<string, string>;
    const i18n = await load('i18n'), { QuestWindows } = await load('ui/questWindows');
    document.body.replaceChildren();
    const quests = new QuestWindows({ connection: { onPacket() {}, send() {} }, hero: { name: 'Hero', level: 220, classNumber: 1 }, message() {} });
    await i18n.setLanguage('vi');
    for (let i = 0; i < 100 && !quests.log; i++) await new Promise((resolve) => setTimeout(resolve, 100));
    const plain = (text: string) => text.replaceAll(';', ' ').split(/\s+/).join(' ').trim();
    const wrong: string[] = [], outside: string[] = [];
    const states = [...quests.log.scripts.dialogues.keys()] as number[];
    const dialog = quests.dialogue;
    quests.log.npcIndex = states[0] >>> 16;
    await dialog.opening();
    await document.fonts.load('12px "DejaVu Sans"', 'aạ'); // the font which the lines are cut by
    for (const key of states) {
      quests.log.npcIndex = key >>> 16;
      dialog.setContents(key & 0xffff);
      const wanted = vietnamese[quests.log.npcDialogueWords(key & 0xffff)];
      if (plain(dialog.npcLines.join(' ')) !== plain(wanted ?? 'no translation')) wrong.push(`${key >>> 16}:${key & 0xffff} ${dialog.npcLines.join(' ')}`);
      dialog.npcPage = dialog.maxNpcPage;
      dialog.showAnswers = true;
      dialog.sync();
      await new Promise((resolve) => setTimeout(resolve));
      const panel = dialog.view.doc.$('#panel').getBoundingClientRect();
      for (const element of dialog.view.doc.root.querySelectorAll('#npc_lines_container *, #answers_container *')) {
        const text = element.children.length ? '' : (element.textContent ?? '').trim();
        if (!text) continue;
        if (vietnamese[text.replace(/^\d+\. /, '')]) wrong.push(text);
        const range = document.createRange();
        range.selectNodeContents(element);
        const box = range.getBoundingClientRect();
        if (box.width && (box.left < panel.left - 1 || box.right > panel.right + 1 || box.bottom > panel.bottom + 1)) outside.push(text);
      }
    }
    return { count: states.length, wrong, outside };
  });
  expect(result.count).toBeGreaterThan(50);
  expect(result.wrong).toEqual([]);
  expect(result.outside).toEqual([]);
});

for (const [name, width, height] of [['desktop', 1366, 768], ['phone', 844, 390]] as const) {
  test(`the quests' dialogs are whole in Vietnamese, the numbered answers too (${name})`, async ({ page }) => {
    test.setTimeout(120_000);
    await page.setViewportSize({ width, height });
    await page.goto('/index.html');
    const result = await page.evaluate(async () => {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
      const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
      const vietnamese = (await (await fetch('/data/Local/QuestWords_vi.json')).json()) as Record<string, string>;
      const i18n = await load('i18n'), { QuestWindows } = await load('ui/questWindows');
      document.body.replaceChildren();
      const quests = new QuestWindows({ connection: { onPacket() {}, send() {} }, hero: { name: 'Hero', level: 220, classNumber: 1 }, message() {} });
      await i18n.setLanguage('vi');
      for (let i = 0; i < 100 && !quests.log; i++) await new Promise((resolve) => setTimeout(resolve, 100));
      const english = new Set(Object.keys(vietnamese).filter((text) => vietnamese[text].trim() !== text.trim()).map((text) => text.trim()));
      const left = new Set<string>(), outside = new Set<string>();
      let steps = 0;
      // The lines are cut by the widths of the window's font, which the page only knows once a window was open.
      await quests.showProgress([...quests.log.scripts.progress.keys()][0], false);
      await document.fonts.load('12px "DejaVu Sans"', 'aạ');
      for (const [index, entry] of quests.log.scripts.progress) {
        // Only steps with answers (the others need the server's list of what the quest asks for) which the server gives out.
        if (!entry.answers[0] || !english.has((quests.log.npcWords(index) ?? '').trim())) continue;
        steps++;
        await quests.showProgress(index, false);
        const dialog = quests.progress;
        dialog.npcPage = dialog.maxNpcPage;
        dialog.lower = 1;
        dialog.sync();
        await new Promise((resolve) => setTimeout(resolve)); // the page's texts are translated when they appear
        const panel = dialog.view.doc.$('#panel').getBoundingClientRect();
        for (const element of dialog.view.doc.root.querySelectorAll('*')) {
          const text = element.children.length ? '' : (element.textContent ?? '').trim();
          if (!text) continue;
          if (english.has(text.replace(/^\d\./, ''))) left.add(text);
          const range = document.createRange();
          range.selectNodeContents(element);
          const box = range.getBoundingClientRect();
          if (box.width && (box.left < panel.left - 1 || box.right > panel.right + 1 || box.bottom > panel.bottom + 1)) outside.add(text);
        }
      }
      return { steps, left: [...left], outside: [...outside] };
    });
    expect(result.steps).toBeGreaterThan(80);
    expect(result.left).toEqual([]);
    expect(result.outside).toEqual([]);
  });
}
