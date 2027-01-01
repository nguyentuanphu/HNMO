// The character window's texts stay inside its frame and are all in the chosen language, for every class and window size.
// The real window is opened with high values and without a game server; each text is measured as the browser drew it.
import { test, expect, type Page } from '@playwright/test';

interface CharacterWindowUnderTest { open(): Promise<void>; close(): void }
type Win = Window & { __open(classIndex: number, classLevel: number): Promise<void> };

const SIZES = [[667, 375], [844, 390], [800, 600], [1280, 720], [1920, 1080]] as const;
const CLASSES = { s6: [0, 1, 2, 3, 4, 5, 6], s9: [0, 1, 2, 3, 4, 5, 6], arena: [0, 1, 2, 3, 4, 5, 6], classic: [0, 1, 2, 3] };

async function setUp(page: Page, season: string, language: string): Promise<void> {
  await page.goto(`/index.html${season === 's6' ? '' : `?season=${season}`}`);
  await page.evaluate(async ({ season, language }) => {
    const load = (file: string) => import(`/js/${file}` as string);
    const nothing = () => undefined;
    const connection = { onPacket: () => nothing, send: nothing };
    const dataRoot = await load('dataRoot.js') as { parseSeason(value: unknown): string; setSeason(key: string): void };
    dataRoot.setSeason(dataRoot.parseSeason(season));
    const { CharacterWindow } = await load('ui/characterWindow.js') as { CharacterWindow: new (options: unknown) => CharacterWindowUnderTest };
    const { CharacterStats } = await load('game/stats.js') as { CharacterStats: new (...values: unknown[]) => unknown };
    const { Inventory } = await load('game/inventory.js') as { Inventory: new (...values: unknown[]) => unknown };
    await (await load('i18n.js') as { setLanguage(code: string): Promise<void> }).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    let shown: CharacterWindowUnderTest | null = null;
    (window as unknown as Win).__open = async (classIndex, classLevel) => {
      shown?.close();
      const stats = new CharacterStats(connection, 400, {
        CurrentExperience: 3512340000, ExperienceForNextLevel: 3640120000, LevelUpPoints: 12345,
        Strength: 300000, Agility: 300000, Vitality: 300000, Energy: 300000, Leadership: 300000,
        CurrentHealth: 129000, MaximumHealth: 142000, CurrentMana: 116000, MaximumMana: 119000, AttackSpeed: 262, MagicSpeed: 240,
        Resets: 1207, UsedFruitPoints: 112, MaxFruitPoints: 127, UsedNegativeFruitPoints: 101, MaxNegativeFruitPoints: 127,
      });
      shown = new CharacterWindow({ connection, stats, inventory: new Inventory(connection, { money: 0 }), classIndex, classLevel, name: 'HeroOfTen1', serverName: 'HNMO' });
      await shown.open();
    };
  }, { season, language });
  await page.evaluate(() => document.fonts.ready);
}

/** Each text of the window with what is wrong about it. */
const faults = (page: Page) => page.evaluate(() => {
  const root = document.querySelector('.rml-character_info')!.shadowRoot!;
  const panel = root.querySelector('#panel')!;
  const frame = panel.getBoundingClientRect();
  const s9 = panel.classList.contains('s9-frame');
  const scale = frame.width / (s9 ? 327 : 190);
  const found: string[] = [];
  const texts: string[] = [];
  // The glyphs' own height: a capital with its accents, and the letters which go below the line.
  const boxes: { element: Element; text: string; left: number; right: number; top: number; bottom: number }[] = [];
  const context = document.createElement('canvas').getContext('2d')!;
  const obstacles = [...root.querySelectorAll('.stat-btn, .info-btn, #frame_corner_close')].filter((button) => button.getClientRects().length > 0);
  for (const element of root.querySelectorAll('#name, #classname, .level-text, .level-label, .level-value, .resets-text, .levelup-point-text, .levelup-point-label, .levelup-point-value, .exp-text, .point-probability-text, .point-text, .kills-text, .attr-label, .attr-value, .attr-lines span, #btn_quest, .s9-caption-words')) {
    const text = element.textContent ?? '';
    if (!text || element.getClientRects().length === 0) continue;
    texts.push(text);
    const range = document.createRange();
    range.selectNodeContents(element.querySelector('.text-fit') ?? element);
    const drawn = range.getBoundingClientRect();
    const minLeft = frame.left + (s9 ? 20 : 11) * scale;
    const maxRight = frame.right - (s9 ? 20 : 12) * scale;
    if (drawn.left < minLeft || drawn.right > maxRight) found.push(`outside the frame: ${text}`);
    const lineCount = new Set([...range.getClientRects()].map((line) => Math.round(line.top / 2))).size;
    const caption = s9 && element.classList.contains('s9-caption-words');
    if (lineCount > 1 && !caption) found.push(`on two lines: ${text}`);
    if (caption) {
      const button = element.closest('.info-btn');
      if (button) {
        const buttonBox = button.getBoundingClientRect();
        if (drawn.left < buttonBox.left - 0.5 || drawn.right > buttonBox.right + 0.5 || drawn.top < buttonBox.top - 0.5 || drawn.bottom > buttonBox.bottom + 0.5) {
          found.push(`outside its button: ${text}`);
        }
      }
    }
    if (text.endsWith('..')) found.push(`cut: ${text}`);
    if (element.classList.contains('attr-label')) {
      const plateLeft = frame.left + (s9 ? 22 : 14) * scale;
      const plateRight = frame.left + (s9 ? 166 : 84) * scale;
      if (drawn.left < plateLeft || drawn.right > plateRight) found.push(`wider than its plate: ${text}`);
    }
    if (element.matches('.level-text, .exp-text, .point-probability-text, .point-text') && drawn.right > (s9 ? frame.left + 305 * scale : frame.right - 18 * scale)) {
      found.push(`outside the summary box: ${text}`);
    }
    if (lineCount > 1) {
      for (const line of range.getClientRects()) {
        boxes.push({ element, text, left: line.left, right: line.right, top: line.top + line.height * 0.15, bottom: line.bottom - line.height * 0.15 });
      }
    } else {
      const style = getComputedStyle(element);
      context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
      context.textRendering = 'geometricPrecision'; // as the windows draw their texts
      const glyphs = context.measureText(text);
      // In S9 the panel itself is scaled rather than counter-scaling each text, so CSS fontSize is in canvas units.
      const factor = s9 && glyphs.width > 0 ? drawn.width / glyphs.width : 1;
      const ascent = glyphs.fontBoundingBoxAscent * factor;
      const descent = glyphs.fontBoundingBoxDescent * factor;
      const baseline = drawn.top + (drawn.height - ascent - descent) / 2 + ascent;
      boxes.push({ element, text, left: drawn.left, right: drawn.right, top: baseline - glyphs.actualBoundingBoxAscent * factor, bottom: baseline + glyphs.actualBoundingBoxDescent * factor });
    }
  }
  const cross = (a: { left: number; right: number; top: number; bottom: number }, b: { left: number; right: number; top: number; bottom: number }) =>
    a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
  boxes.forEach((box, i) => {
    for (const other of boxes.slice(i + 1)) if (other.element !== box.element && cross(box, other)) found.push(`"${box.text}" on "${other.text}"`);
    for (const button of obstacles) if (!button.contains(box.element) && cross(box, button.getBoundingClientRect())) found.push(`"${box.text}" on the button ${button.id}`);
  });
  return { found, texts, s9 };
});

for (const season of ['s6', 's9', 'arena', 'classic'] as const) {
  for (const language of ['en', 'vi']) {
    test(`every text fits the character window (${season}, ${language})`, async ({ page }) => {
      await setUp(page, season, language);
      for (const [width, height] of SIZES) {
        await page.setViewportSize({ width, height });
        for (const classIndex of CLASSES[season]) {
          for (const classLevel of season === 'classic' ? [1, 2] : [1, 3]) {
            const where = `${width}x${height}, class ${classIndex}, step ${classLevel}`;
            await page.evaluate(([index, level]) => (window as unknown as Win).__open(index, level), [classIndex, classLevel]);
            if (season === 's9') {
              await page.waitForFunction(() => Boolean(document.querySelector('.rml-character_info')?.shadowRoot?.querySelector('#btn_pet .s9-caption-words')?.textContent?.trim()));
            }
            // The theme's font comes with the first window; the window measures its texts again every 100 ms.
            await expect.poll(async () => (await faults(page)).found, { message: where }).toEqual([]);
            const { texts, s9 } = await faults(page);
            expect(s9, where).toBe(season === 's9');
            expect(texts.length, where).toBeGreaterThan(15);
            if (language === 'vi') {
              expect(texts.filter((text) => /fruit|critical|damage|dmg|attack|defen|speed|rate\b|spell|added|removed|point|level|\bpet\b|\bquest\b|năng lượng: /i.test(text)), where).toEqual([]);
              expect(texts.some((text) => /^Mana(?::|\s|\d|$)/.test(text)), where).toBe(true);
              if (season === 's9') {
                expect(texts, where).toEqual(expect.arrayContaining(['Cấp độ', 'Điểm', 'Thú nuôi', 'Nhiệm vụ']));
              }
            }
          }
        }
      }
    });
  }
}

test('the class name and the server name are never shown on each other', async ({ page }) => {
  await setUp(page, 's6', 'en');
  await page.evaluate(() => (window as unknown as Win).__open(1, 1));
  const seen = await page.evaluate(async () => {
    const root = document.querySelector('.rml-character_info')!.shadowRoot!;
    const shown = (selector: string) => Number(getComputedStyle(root.querySelector(selector)!).opacity) > 0;
    const seen = { both: 0, className: 0, serverName: 0 };
    for (let i = 0; i < 70; i++) { // a whole wave: 6.3 seconds
      const [className, serverName] = [shown('#classname'), shown('#servername')];
      if (className && serverName) seen.both++; else if (className) seen.className++; else if (serverName) seen.serverName++;
      await new Promise((done) => setTimeout(done, 100));
    }
    return seen;
  });
  expect(seen.both).toBe(0);
  expect(seen.className).toBeGreaterThan(5);
  expect(seen.serverName).toBeGreaterThan(5);
});

test('a text with a percent sign is translated, with and without values', async ({ page }) => {
  await page.goto('/index.html');
  const translated = await page.evaluate(async () => {
    const { setLanguage, translate } = await import('/js/i18n.js' as string) as { setLanguage(code: string): Promise<void>; translate(text: string): string | null };
    await setLanguage('vi');
    return ['Critical damage rate: 30%', 'Skill Damage: 212%', 'Critical damage rate: 5% (+3%)', 'Defense success rate +10%', 'Defense success rate +10%%'].map(translate);
  });
  expect(translated).toEqual(['Tỉ lệ chí mạng: 30%', 'Sát thương kỹ năng: 212%', 'Tỉ lệ chí mạng: 5% (+3%)', 'Khả năng tránh đòn +10%', 'Khả năng tránh đòn +10%%']);
});
