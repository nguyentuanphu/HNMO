import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const { monsters } = JSON.parse(await readFile(new URL('../../src/bin/Data/Monsters/Monsters.json', import.meta.url), 'utf8'));
const nameOf = new Map(monsters.flatMap(({ name, numbers }) => numbers.map(({ number }) => [number, name])));

test('names without a meaning stay as in English in Vietnamese', () => {
  for (const [number, word] of Object.entries({
    58: 'Tantalos', 70: 'Rainier', 82: 'Tantalos', 368: 'Elpis', 504: 'Gaion Kharein', 505: 'Jerint', 507: 'Erkanne', 508: 'Destler',
    509: 'Vermont', 510: 'Kato', 511: 'Galia', 522: 'Jerint', 533: 'Doppelganger', 534: 'Doppelganger', 535: 'Doppelganger',
    536: 'Doppelganger', 537: 'Doppelganger', 538: 'Doppelganger', 539: 'Doppelganger',
  })) {
    const { en, vi } = nameOf.get(Number(number));
    assert.ok(en.includes(word), `${number}: ${en}`);
    assert.ok(vi.includes(word), `${number}: ${vi}`);
  }
});

test('the ranks of the empire guardian event are translated, not named after another monster', () => {
  const ranks = { 514: 'Chỉ Huy Hiệp Sĩ', 515: 'Đại Phù Thủy', 516: 'Sát Thủ Bậc Thầy', 517: 'Đội Trưởng Kỵ Binh', 519: 'Quân Y', 520: 'Hiệp Sĩ', 521: 'Cận Vệ' };
  for (const [number, vi] of Object.entries(ranks)) assert.equal(nameOf.get(Number(number)).vi, vi);
});

test('the Death King has the same Vietnamese name in the game data and in the web dictionary', async () => {
  const { texts } = JSON.parse(await readFile(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8'));
  assert.equal(nameOf.get(55).vi, 'Vua Tử Thần');
  assert.equal(texts['Death King'], nameOf.get(55).vi);
});
