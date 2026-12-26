import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const guidePath = path.resolve(__dirname, '../public/guide.html');
const html = fs.readFileSync(guidePath, 'utf8');

const strip = (s) => s.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
const getRows = (tableHtml) =>
  [...tableHtml.matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/g)].map((m) =>
    [...m[1].matchAll(/<t[hd][^>]*>([\s\S]*?)<\/t[hd]>/g)].map((c) => c[1]),
  );
const getListItems = (listHtml) => [...listHtml.matchAll(/<li[^>]*>([\s\S]*?)<\/li>/g)].map((m) => m[1]);

const normalizeNums = (s) =>
  [...strip(s).matchAll(/\d+(?:[.,]\d+)?/g)].map((m) => m[0].replace(/[,.](?=\d{3}(?:\D|$))/g, ''));

const extractCommands = (s) => {
  const out = new Set();
  for (const m of s.matchAll(/<code>([\s\S]*?)<\/code>/g)) {
    for (const c of strip(m[1]).matchAll(/\/[a-zA-Z0-9_]+/g)) {
      out.add(c[0].toLowerCase());
    }
  }
  return [...out];
};

const extractKbdTokens = (s) => {
  const out = new Set();
  for (const m of s.matchAll(/<kbd>([\s\S]*?)<\/kbd>/g)) {
    for (const part of strip(m[1]).split('+')) {
      const token = part.trim().toLowerCase();
      if (token) out.add(token);
    }
  }
  return [...out];
};

test('Vietnamese guide tables and lists match English row counts, non-empty cells, numbers, commands and keys', () => {
  const enTables = [...html.matchAll(/<table data-guide-lang="en"[^>]*>([\s\S]*?)<\/table>/g)].map((m) => getRows(m[1]));
  const viTables = [...html.matchAll(/<table data-guide-lang="vi"[^>]*>([\s\S]*?)<\/table>/g)].map((m) => getRows(m[1]));
  assert.equal(enTables.length, 2);
  assert.equal(viTables.length, 2);

  for (let t = 0; t < 2; t++) {
    const enRows = enTables[t];
    const viRows = viTables[t];
    assert.equal(viRows.length, enRows.length, `Table ${t} row count mismatch`);

    for (let r = 0; r < enRows.length; r++) {
      assert.equal(viRows[r].length, enRows[r].length, `Table ${t} row ${r} cell count mismatch`);
      for (let c = 0; c < enRows[r].length; c++) {
        if (strip(enRows[r][c])) {
          assert.ok(strip(viRows[r][c]).length > 0, `Table ${t} row ${r} col ${c} is empty in Vietnamese`);
        }
      }

      if (r === 0) continue;
      const enRow = enRows[r].join(' ');
      const viRow = viRows[r].join(' ');
      const viNums = normalizeNums(viRow);
      for (const num of normalizeNums(enRow)) {
        assert.ok(viNums.includes(num), `Table ${t} row ${r} missing number "${num}" in Vietnamese`);
      }

      const viCmds = extractCommands(viRow);
      for (const cmd of extractCommands(enRow)) {
        assert.ok(viCmds.includes(cmd), `Table ${t} row ${r} missing command "${cmd}" in Vietnamese`);
      }

      const viKbds = extractKbdTokens(viRow);
      for (const kbd of extractKbdTokens(enRow)) {
        assert.ok(viKbds.includes(kbd), `Table ${t} row ${r} missing key "${kbd}" in Vietnamese`);
      }
    }
  }

  const enOls = [...html.matchAll(/<ol data-guide-lang="en"[^>]*>([\s\S]*?)<\/ol>/g)].map((m) => getListItems(m[1]));
  const viOls = [...html.matchAll(/<ol data-guide-lang="vi"[^>]*>([\s\S]*?)<\/ol>/g)].map((m) => getListItems(m[1]));
  assert.equal(viOls.length, enOls.length);
  for (let i = 0; i < enOls.length; i++) {
    assert.equal(viOls[i].length, enOls[i].length, `OL ${i} item count mismatch`);
  }

  const enUls = [...html.matchAll(/<ul data-guide-lang="en"[^>]*>([\s\S]*?)<\/ul>/g)].map((m) => getListItems(m[1]));
  const viUls = [...html.matchAll(/<ul data-guide-lang="vi"[^>]*>([\s\S]*?)<\/ul>/g)].map((m) => getListItems(m[1]));
  assert.equal(viUls.length, enUls.length);
  for (let i = 0; i < enUls.length; i++) {
    assert.equal(viUls[i].length, enUls[i].length, `UL ${i} item count mismatch`);
    for (let j = 0; j < enUls[i].length; j++) {
      assert.ok(strip(viUls[i][j]).length > 0, `UL ${i} item ${j} is empty in Vietnamese`);
      const viNums = normalizeNums(viUls[i][j]);
      for (const num of normalizeNums(enUls[i][j])) {
        assert.ok(viNums.includes(num), `UL ${i} item ${j} missing number "${num}" in Vietnamese`);
      }
    }
  }

  assert.match(html, /Cưỡi Sói Tinh \(Horn of Fenrir\) yêu cầu đã chuyển chức lần 2 trở lên/);
});
