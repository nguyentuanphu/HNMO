import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

// The admin panel's port differs from season to season, and a player can't open it: these texts name the panel only.
for (const file of ['bridge/Portal.cs', 'bridge/HostAccountCli.cs', 'public/account.html', 'public/data/lang/vi.json', 'src/accountPageTexts.ts', 'src/accountPlay.ts']) {
  test(`${file} gives no fixed address of the admin panel in a message`, async () => {
    const text = await readFile(new URL(`../${file}`, import.meta.url), 'utf8');
    assert.ok(!text.includes('8095/server-control'));
  });
}
