// Generates src/net/packets.generated.ts from the server's packet definitions,
// the same XML files the desktop client's ClientLibrary and the HNMO server generate their code from.
//
// Usage: node tools/generate-packets.mjs <path to the HNMO server>/src/Network/Packets

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
export const DEFAULT_OUTPUT = path.join(HERE, '..', 'src', 'net', 'packets.generated.ts');
export const SOURCES = {
  ConnectServer: 'ConnectServer/ConnectServerPackets.xml',
  ClientToServer: 'ClientToServer/ClientToServerPackets.xml',
  ServerToClient: 'ServerToClient/ServerToClientPackets.xml',
  ChatServer: 'ChatServer/ChatServerPackets.xml',
};
export const ARRAY_ELEMENTS = new Set(['Packet', 'Structure', 'Field', 'Enum', 'EnumValue']);

const VALID_HEADERS = new Set(['C1', 'C2', 'C3', 'C4']);
const HEX_PATTERN = /^(?:0x)?[0-9a-fA-F]+$/;
const INT_PATTERN = /^-?\d+$/;

export function parseHex(value, label = 'hex value') {
  if (value === undefined) return undefined;
  const text = String(value).trim();
  if (!HEX_PATTERN.test(text)) {
    throw new Error(`Invalid ${label}: "${value}"`);
  }
  return parseInt(text, 16);
}

export function parseIntStrict(value, label = 'integer') {
  if (value === undefined) return undefined;
  const text = String(value).trim();
  if (!INT_PATTERN.test(text)) {
    throw new Error(`Invalid ${label}: "${value}"`);
  }
  return parseInt(text, 10);
}

export function validatePacketsDir(packetsDir) {
  if (!packetsDir) {
    throw new Error('Missing packets directory argument.');
  }
  const missing = [];
  for (const [group, relPath] of Object.entries(SOURCES)) {
    const fullPath = path.join(packetsDir, relPath);
    if (!fs.existsSync(fullPath)) {
      missing.push(`${group} (${relPath})`);
    }
  }
  if (missing.length > 0) {
    throw new Error(`Missing packet XML files: ${missing.join(', ')}`);
  }
}

export function convertField(field, context = 'field') {
  if (!field?.Name || !field?.Type) {
    throw new Error(`Invalid ${context}: missing Name or Type`);
  }
  const converted = {
    name: String(field.Name),
    index: parseIntStrict(field.Index, `${context}.${field.Name}.Index`),
    type: String(field.Type),
  };
  if (converted.index === undefined || converted.index < 0) {
    throw new Error(`Invalid ${context}.${field.Name}.Index: must be a non-negative integer`);
  }
  if (field.Length !== undefined) converted.length = parseIntStrict(field.Length, `${context}.${field.Name}.Length`);
  if (field.LeftShifted !== undefined) converted.shift = parseIntStrict(field.LeftShifted, `${context}.${field.Name}.LeftShifted`);
  if (field.TypeName !== undefined) converted.typeName = String(field.TypeName);
  if (field.ItemCountField !== undefined) converted.countField = String(field.ItemCountField);
  if (field.DefaultValue !== undefined) converted.defaultValue = String(field.DefaultValue);
  return converted;
}

export function convertStructures(container, context = 'root') {
  const structures = {};
  for (const structure of container?.Structures?.Structure ?? []) {
    const name = structure?.Name;
    if (!name) {
      throw new Error(`Invalid structure in ${context}: missing Name`);
    }
    if (Object.prototype.hasOwnProperty.call(structures, name)) {
      throw new Error(`Duplicate structure "${name}" in ${context}`);
    }
    const fields = (structure.Fields?.Field ?? []).map((field) => convertField(field, `${context}.${name}`));
    const entry = { fields };
    if (structure.Length !== undefined) {
      entry.length = parseIntStrict(structure.Length, `${context}.${name}.Length`);
    }
    structures[name] = entry;
  }
  return structures;
}

export function convertPacket(packet, group = 'Packets') {
  if (!packet?.Name) {
    throw new Error(`Invalid packet in ${group}: missing Name`);
  }
  const headerType = String(packet.HeaderType ?? '');
  const header = headerType.slice(0, 2);
  if (!VALID_HEADERS.has(header)) {
    throw new Error(`Invalid HeaderType "${headerType}" on packet ${group}.${packet.Name}`);
  }
  const code = parseHex(packet.Code, `${group}.${packet.Name}.Code`);
  if (code === undefined) {
    throw new Error(`Missing Code on packet ${group}.${packet.Name}`);
  }
  const subCode = parseHex(packet.SubCode, `${group}.${packet.Name}.SubCode`);
  const entry = {
    name: String(packet.Name),
    header,
    hasSubCode: headerType.endsWith('WithSubCode'),
    code,
    fields: (packet.Fields?.Field ?? []).map((field) => convertField(field, `${group}.${packet.Name}`)),
    structures: convertStructures(packet, `${group}.${packet.Name}`),
  };
  if (subCode !== undefined) entry.subCode = subCode;
  if (packet.Length !== undefined) entry.length = parseIntStrict(packet.Length, `${group}.${packet.Name}.Length`);
  return entry;
}

export function buildGroupFromRoot(group, root) {
  if (!root || typeof root !== 'object') {
    throw new Error(`Missing PacketDefinitions root in ${group}`);
  }
  const packets = {};
  for (const packet of root.Packets?.Packet ?? []) {
    const converted = convertPacket(packet, group);
    if (Object.prototype.hasOwnProperty.call(packets, converted.name)) {
      throw new Error(`Duplicate packet "${converted.name}" in ${group}`);
    }
    packets[converted.name] = converted;
  }
  return {
    structures: convertStructures(root, group),
    packets,
  };
}

export function formatPacketsModule(output) {
  const counts = Object.entries(output)
    .map(([group, { packets }]) => `${group}: ${Object.keys(packets).length}`)
    .join(', ');
  const banner = `// Generated by tools/generate-packets.mjs from the server's packet definitions. Don't edit.\n// ${counts}\n`;
  const types = "import type { PacketDef, StructureDef } from './packets.js';\n\n"
    + 'export interface PacketGroup { structures: Record<string, StructureDef>; packets: Record<string, PacketDef> }\n\n';
  return {
    counts,
    source: `${banner}${types}export const PACKETS: Record<string, PacketGroup> = ${JSON.stringify(output)};\n`,
  };
}

async function main() {
  const packetsDir = process.argv[2];
  try {
    validatePacketsDir(packetsDir);
  } catch (err) {
    console.error(`${err.message}\nUsage: node tools/generate-packets.mjs <the HNMO server>/src/Network/Packets`);
    process.exit(1);
  }

  const { XMLParser } = await import('fast-xml-parser');
  const parser = new XMLParser({
    ignoreAttributes: true,
    parseTagValue: false,
    isArray: (name) => ARRAY_ELEMENTS.has(name),
  });

  const output = {};
  for (const [group, file] of Object.entries(SOURCES)) {
    const xml = parser.parse(fs.readFileSync(path.join(packetsDir, file), 'utf8'));
    output[group] = buildGroupFromRoot(group, xml.PacketDefinitions);
  }

  const { counts, source } = formatPacketsModule(output);
  fs.mkdirSync(path.dirname(DEFAULT_OUTPUT), { recursive: true });
  const tmpPath = `${DEFAULT_OUTPUT}.tmp`;
  fs.writeFileSync(tmpPath, source);
  fs.renameSync(tmpPath, DEFAULT_OUTPUT);
  console.log(`Wrote ${path.relative(process.cwd(), DEFAULT_OUTPUT)} (${counts})`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  main().catch((err) => {
    console.error(err.message);
    process.exit(1);
  });
}
