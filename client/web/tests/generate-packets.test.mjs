import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import {
  buildGroupFromRoot,
  convertField,
  convertPacket,
  convertStructures,
  formatPacketsModule,
  parseHex,
  parseIntStrict,
  validatePacketsDir,
} from '../tools/generate-packets.mjs';

test('parseHex and parseIntStrict reject malformed values instead of returning NaN', () => {
  assert.equal(parseHex('F4'), 244);
  assert.equal(parseHex('0x03'), 3);
  assert.equal(parseHex(undefined), undefined);
  assert.throws(() => parseHex('ZZ', 'Code'), /Invalid Code/);

  assert.equal(parseIntStrict('42'), 42);
  assert.equal(parseIntStrict(undefined), undefined);
  assert.throws(() => parseIntStrict('12px', 'Length'), /Invalid Length/);
});

test('convertField validates required fields and non-negative index', () => {
  assert.deepEqual(
    convertField({ Name: 'ServerId', Index: '4', Type: 'ShortLittleEndian', Length: '2' }),
    { name: 'ServerId', index: 4, type: 'ShortLittleEndian', length: 2 },
  );
  assert.throws(() => convertField({ Index: '4', Type: 'Byte' }), /missing Name or Type/);
  assert.throws(() => convertField({ Name: 'Bad', Index: '-1', Type: 'Byte' }), /non-negative/);
});

test('convertStructures and buildGroupFromRoot reject duplicate names', () => {
  assert.throws(
    () => convertStructures({
      Structures: {
        Structure: [
          { Name: 'Dup', Length: '2', Fields: { Field: [] } },
          { Name: 'Dup', Length: '4', Fields: { Field: [] } },
        ],
      },
    }),
    /Duplicate structure "Dup"/,
  );

  assert.throws(
    () => buildGroupFromRoot('ServerToClient', {
      Packets: {
        Packet: [
          { Name: 'Ping', HeaderType: 'C1Header', Code: '0E', Fields: { Field: [] } },
          { Name: 'Ping', HeaderType: 'C1Header', Code: '0E', Fields: { Field: [] } },
        ],
      },
    }),
    /Duplicate packet "Ping"/,
  );
});

test('convertPacket rejects invalid HeaderType and missing Code', () => {
  assert.throws(
    () => convertPacket({ Name: 'BadHeader', HeaderType: 'XX', Code: '01' }),
    /Invalid HeaderType/,
  );
  assert.throws(
    () => convertPacket({ Name: 'NoCode', HeaderType: 'C1Header' }),
    /Missing Code/,
  );
});

test('validatePacketsDir verifies all four XML sources and formatPacketsModule emits banner', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-pkts-'));
  try {
    fs.mkdirSync(path.join(dir, 'ServerToClient'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'ServerToClient', 'ServerToClientPackets.xml'), '<PacketDefinitions />');
    assert.throws(() => validatePacketsDir(dir), /ConnectServer/);

    for (const sub of ['ConnectServer', 'ClientToServer', 'ChatServer']) {
      fs.mkdirSync(path.join(dir, sub), { recursive: true });
      fs.writeFileSync(path.join(dir, sub, `${sub}Packets.xml`), '<PacketDefinitions />');
    }
    assert.doesNotThrow(() => validatePacketsDir(dir));
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }

  const formatted = formatPacketsModule({
    ConnectServer: { structures: {}, packets: { Hello: { name: 'Hello' } } },
  });
  assert.equal(formatted.counts, 'ConnectServer: 1');
  assert.match(formatted.source, /export const PACKETS:/);
});
