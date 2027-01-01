import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const publicDir = path.join(webRoot, 'public');

test('all public HTML pages start with neutral HNMO title and applyGameName replaces it with the server name', async () => {
  const htmlFiles = fs.readdirSync(publicDir).filter((f) => f.endsWith('.html')).sort();
  assert.ok(htmlFiles.length >= 12, `expected >= 12 public HTML files, got ${htmlFiles.length}`);

  const initialTitles = [];
  for (const file of htmlFiles) {
    const html = fs.readFileSync(path.join(publicDir, file), 'utf8');
    const match = html.match(/<title>([^<]*)<\/title>/i);
    assert.ok(match, `${file}: missing <title>`);
    const title = match[1].replace(/&amp;/g, '&');
    assert.equal(title.includes('{game}'), false, `${file}: title must not contain {game}`);
    assert.equal(/Mu Online/i.test(title), false, `${file}: title must not name Mu Online`);
    assert.ok(title === 'HNMO' || title.startsWith('HNMO · '), `${file}: expected neutral HNMO title, got "${title}"`);
    initialTitles.push({ file, title });
  }

  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  try {
    globalThis.fetch = async (url) => {
      if (String(url).startsWith('/game-name.json')) {
        return new Response(JSON.stringify({ name: 'Asteria Server', links: {} }), { status: 200 });
      }
      return new Response('{}', { status: 200 });
    };
    for (const { file, title } of initialTitles) {
      const fakeDoc = {
        title,
        querySelectorAll: () => [],
      };
      globalThis.document = fakeDoc;
      const { loadGameName } = await import(`../public/js/gameName.js?pt=${file}-${Date.now()}`);
      await loadGameName();
      const suffix = title.slice('HNMO'.length);
      assert.equal(fakeDoc.title, `Asteria Server${suffix}`, `${file}: applyGameName failed to keep suffix`);
    }
  } finally {
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
  }
});
