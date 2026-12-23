// Long names and long translations stay inside their buttons: the server list's groups and the friend window's tabs.
// Needs only the web client (no game server).
import { expect, test, type Page } from '@playwright/test';

const shots = 'test-results/long-texts';

async function start(page: Page, theme: string, language: string): Promise<void> {
  await page.goto('/index.html');
  await page.evaluate(async ({ theme, language }) => {
    const { setTheme } = await import('/js/ui/rml.js' as string);
    const { setLanguage } = await import('/js/i18n.js' as string);
    document.body.replaceChildren();
    document.body.style.background = '#223';
    setTheme(theme);
    await setLanguage(language);
  }, { theme, language });
}

for (const theme of ['legacy']) { // the web game's only theme
  test(`a world with a 16-letter name shows its season whole in the server list (${theme})`, async ({ page }) => {
    await start(page, theme, 'en');
    for (const size of [{ width: 1280, height: 720 }, { width: 1920, height: 1080 }, { width: 390, height: 844 }, { width: 320, height: 640 }]) {
      await page.setViewportSize(size);
      const cut = await page.evaluate(async () => {
        const { openServerSelect } = await import('/js/ui/serverSelectWindow.js' as string);
        const label = 'WWWWWWWWWWWWWWWW (Classic 0.97d)';
        const group = (name: string) => ({ label: name, description: '', servers: [{ server: 1, name: 'x', groupName: name, channel: 1, load: 5 }] });
        const list = await openServerSelect({ groups: [group(label), group('Origin (S6.3)')], vi: false, onPick() {}, onBusy() {} });
        (window as unknown as { list: unknown }).list = list;
        await new Promise((resolve) => setTimeout(resolve, 600));
        const button = list.document.root.querySelector('.server-group-btn') as HTMLElement;
        const range = document.createRange();
        range.selectNodeContents(button.querySelector('.button-label') as HTMLElement);
        // The column cuts off what is wider than itself.
        const column = list.document.root.querySelector('#group_col') as HTMLElement;
        const text = range.getBoundingClientRect(), frame = button.getBoundingClientRect(), clip = column.getBoundingClientRect();
        const box = { left: Math.max(frame.left, clip.left), right: Math.min(frame.right, clip.right) };
        return { left: text.left - box.left, right: box.right - text.right, screen: Math.min(box.left, innerWidth - box.right) };
      });
      await page.screenshot({ path: `${shots}/servers-${theme}-${size.width}.png` });
      await page.evaluate(() => (window as unknown as { list: { close(): void } }).list.close());
      expect(cut.left, `${size.width}: ${JSON.stringify(cut)}`).toBeGreaterThanOrEqual(0);
      expect(cut.right, `${size.width}: ${JSON.stringify(cut)}`).toBeGreaterThanOrEqual(0);
      expect(cut.screen, `${size.width}: ${JSON.stringify(cut)}`).toBeGreaterThanOrEqual(0);
    }
  });

  for (const language of ['en', 'vi']) {
    test(`the friend window's tabs don't cover each other (${theme}, ${language})`, async ({ page }) => {
      await start(page, theme, language);
      await page.evaluate(async () => {
        const { FriendWindow } = await import('/js/ui/friendWindows.js' as string);
        const messenger = { friends: [], letters: [], serverEnabled: true, newMailAlert: false, friendSort: 0, letterSort: 2, onChange() {}, requestList() {} };
        await new FriendWindow({ messenger, heroName: 'Hero' }).toggle();
      });
      await expect(page.locator('.rml-friend_shell #reject')).toBeVisible();
      await page.waitForTimeout(500);
      await page.screenshot({ path: `${shots}/friend-${theme}-${language}.png` });
      const boxes = await page.evaluate(() => {
        const root = document.querySelector('.rml-friend_shell') as HTMLElement;
        const all = [root, ...root.querySelectorAll('*')].flatMap((e) => (e.shadowRoot ? [e.shadowRoot] : []));
        const find = (selector: string) => [root, ...all].flatMap((r) => [...r.querySelectorAll<HTMLElement>(selector)]);
        return [...find('#tabs .btn'), ...find('#reject')].map((element) => {
          const range = document.createRange();
          range.selectNodeContents(element);
          const box = element.getBoundingClientRect(), text = range.getBoundingClientRect();
          return { label: element.textContent?.trim() ?? '', left: box.left, right: box.right, textLeft: text.left, textRight: text.right };
        });
      });
      expect(boxes).toHaveLength(4);
      boxes.forEach((box, index) => {
        const all = JSON.stringify(boxes);
        expect(box.textLeft, `${box.label} ${all}`).toBeGreaterThanOrEqual(box.left - 0.5);
        expect(box.textRight, `${box.label} ${all}`).toBeLessThanOrEqual(box.right + 0.5);
        if (index > 0) expect(box.left, `${box.label} ${all}`).toBeGreaterThanOrEqual(boxes[index - 1].right - 0.5);
      });
    });
  }
}

test('a friend request is asked in the player\'s language, with the name', async ({ page }) => {
  await start(page, 'legacy', 'vi');
  expect(await page.evaluate(async () => {
    const { translate } = await import('/js/i18n.js' as string);
    return translate('Hero has requested to list you as a friend.');
  })).toBe('Hero vừa gửi yêu cầu kết bạn!');
});
