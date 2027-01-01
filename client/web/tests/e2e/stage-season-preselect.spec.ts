import { expect, test } from '@playwright/test';

const SEASONS = [
  { id: 's6', label: 'Season 6.3', server: 'S6-Sub1' },
  { id: 's9', label: 'Season 9', server: 'S9-Sub1' },
  { id: 'classic', label: 'Classic 0.97d', server: 'Classic-Sub1' },
  { id: 'arena', label: 'Arena', server: 'Arena-Sub1' },
] as const;

test('index.html has neutral title before script runs', async ({ page }) => {
  await page.route('**/*.js', (route) => route.abort());
  await page.goto('/index.html', { waitUntil: 'domcontentloaded' });
  const title = await page.title();
  expect(title).not.toContain('{game}');
  expect(title.length).toBeGreaterThan(0);
});

for (const target of SEASONS) {
  test(`preferred season ${target.id} is placed first and highlighted on server select`, async ({ page }) => {
    await page.goto('/index.html');
    const result = await page.evaluate(async (seasonId) => {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      const { openServerSelect } = await import('/js/ui/serverSelectWindow.js' as any);
      const all = [
        { id: 's6', label: 'Season 6.3', server: 'S6-Sub1' },
        { id: 's9', label: 'Season 9', server: 'S9-Sub1' },
        { id: 'classic', label: 'Classic 0.97d', server: 'Classic-Sub1' },
        { id: 'arena', label: 'Arena', server: 'Arena-Sub1' },
      ];
      const ordered = [
        ...all.filter((s) => s.id === seasonId),
        ...all.filter((s) => s.id !== seasonId),
      ];
      let pickedName = '';
      const win = await openServerSelect({
        groups: ordered.map((s) => ({
          label: s.label,
          description: `${s.label} description`,
          preferred: s.id === seasonId,
          servers: [{ server: { id: 1, name: s.server }, name: s.server, load: 10 }],
        })),
        vi: false,
        onPick: (srv: { name: string }) => { pickedName = srv.name; },
        onBusy: () => undefined,
      });
      await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      const root = win.document.host.shadowRoot as ShadowRoot;
      const groupButtons = [...root.querySelectorAll<HTMLElement>('.server-group-btn')].map((b) => ({
        text: b.textContent?.trim() ?? '',
        checked: b.classList.contains('checked') || b.getAttribute('aria-pressed') === 'true' || b.hasAttribute('checked'),
      }));
      const serverRow = root.querySelector<HTMLElement>('.server-row:not(.server-row-sizer)');
      const serverVisible = Boolean(serverRow && serverRow.textContent?.includes(ordered[0].server));
      serverRow?.click();
      win.close();
      return { openGroup: win.openGroup, groupButtons, serverVisible, pickedName };
    }, target.id);

    expect(result.openGroup).toBe(0);
    expect(result.groupButtons[0]?.text).toContain(target.label);
    expect(result.groupButtons[0]?.checked).toBe(true);
    expect(result.serverVisible).toBe(true);
    expect(result.pickedName).toBe(target.server);
  });
}
