// The texts of the quests which the server gives out, each with its place, and a check of a translation of them.
//   node tools/lang/quest-texts.mjs                    how many there are
//   node tools/lang/quest-texts.mjs list               one line each: places, role, text (tabs between)
//   node tools/lang/quest-texts.mjs check <file.json>  { "English": "translation", … }: what is missing or damaged
// Which quests there are is read from the server's own initialization, the words from the game's quest script.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const REPOSITORY = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../..');
const SERVER = 'server/src/Persistence/Initialization/';
const QUEST_FILES = ['VersionSeasonSix/Quests.cs', 'Updates/EpisodeQuestsUpdatePlugIn.cs'];
const DATA_FOLDERS = ['client/src/bin/Data', 'client/src/bin/Data_S9'];
const BUX = [0xfc, 0xcf, 0xab];
const PROGRESS_RECORD = 41;

const bux = (bytes) => bytes.map((value, i) => value ^ BUX[i % 3]);

/** The quests in a C# source: group, starting step, own step, step after a refusal. */
export function questsOf(source) {
  const groups = new Map([...source.matchAll(/const \w+ (\w+Group) = (\d+);/g)].map(([, name, value]) => [name, Number(value)]));
  const calls = [...source.matchAll(/\b(?:CreateQuest|EnsureQuest)\((?!\s*(?:IContext|LocalizedString name))[^;{]*?QuestNames\.(\w+)\), *(\w+), *(\d+), *(\d+), *(\d+),/g)];
  return calls.map(([, name, group, start, number, refuse]) => {
    const value = /^\d+$/.test(group) ? Number(group) : groups.get(group);
    if (value === undefined) throw new Error(`Unknown quest group ${group} of ${name}`);
    return { name, group: value, steps: [...new Set([start, number, refuse].map(Number))].filter((step) => step > 0) };
  });
}

/** QuestWords_*.bmd: the texts by number. */
export function readWords(file) {
  const words = new Map();
  for (let at = 0; at + 6 <= file.length;) {
    const header = new DataView(bux(file.slice(at, at + 6)).buffer);
    const id = header.getInt32(0, true), length = header.getInt16(4, true);
    at += 6;
    if (length < 0 || at + length > file.length) throw new Error(`The quest words are cut short at ${at}`);
    const text = bux(file.slice(at, at + length)), end = text.indexOf(0);
    words.set(id, new TextDecoder().decode(end < 0 ? text : text.subarray(0, end)));
    at += length;
  }
  return words;
}

/** QuestProgress.bmd: which texts a step shows, by group * 65536 + step. */
export function readProgress(file) {
  const steps = new Map();
  for (let at = 0; at + PROGRESS_RECORD <= file.length; at += PROGRESS_RECORD) {
    const record = bux(file.slice(at, at + PROGRESS_RECORD)), view = new DataView(record.buffer);
    const answers = [0, 1, 2, 3, 4].map((i) => [`answer ${i + 1}`, view.getInt32(13 + i * 4, true)]);
    steps.set(view.getUint32(0, true), [['subject', view.getInt32(33, true)], ['summary', view.getInt32(37, true)],
      ['npc', view.getInt32(5, true)], ['player', view.getInt32(9, true)], ...answers]);
  }
  return steps;
}

/** Adds each text of the quests to `texts` (text -> places) and gives the steps which have no script. */
export function collect(quests, steps, words, texts = new Map()) {
  const without = [];
  for (const quest of quests) {
    for (const step of quest.steps) {
      const shown = steps.get(quest.group * 65536 + step);
      if (!shown) { without.push(`${quest.group}/${step} ${quest.name}`); continue; }
      for (const [role, id] of shown) {
        const text = words.get(id);
        if (!text?.trim()) continue;
        if (!texts.has(text)) texts.set(text, new Set());
        texts.get(text).add(`${quest.group}/${step} ${role}`);
      }
    }
  }
  return without;
}

const marks = {
  'line marks (;)': (text) => text.match(/;/g) ?? [],
  numbers: (text) => (text.match(/\d+(?:[.,]\d{3})*/g) ?? []).map((number) => number.replace(/[.,]/g, '')).sort(),
  'keys in brackets': (text) => (text.match(/\([A-Z](?:\/[A-Z])*\)/g) ?? []).sort(),
  placeholders: (text) => text.match(/%[-+ 0#]*\d*(?:\.\d+)?[a-z%]|\{\w+\}/gi) ?? [],
};

/** What is wrong with a translation of the texts; empty when all is there. */
export function check(texts, translation) {
  const faults = [];
  for (const [english, places] of texts) {
    const place = [...places][0], text = translation[english];
    if (typeof text !== 'string' || !text.trim()) { faults.push(`${place}: missing: ${english}`); continue; }
    for (const [name, of] of Object.entries(marks)) {
      if (of(english).join(' ') !== of(text).join(' ')) faults.push(`${place}: other ${name}: ${english} => ${text}`);
    }
    if (text.split(';').some((line, i) => !line.trim() && english.split(';')[i]?.trim())) faults.push(`${place}: an empty line: ${text}`);
  }
  for (const english of Object.keys(translation)) if (!texts.has(english)) faults.push(`no quest shows: ${english}`);
  return faults;
}

/** All quests of the server and their texts in every data folder that is there. */
export function load(repository = REPOSITORY) {
  const quests = QUEST_FILES.flatMap((file) => questsOf(readFileSync(path.join(repository, SERVER, file), 'utf8')));
  const texts = new Map(), without = [];
  for (const folder of DATA_FOLDERS) {
    const local = path.join(repository, folder, 'Local'), words = path.join(local, 'Eng/QuestWords_eng.bmd');
    if (!existsSync(words)) continue;
    const own = path.join(local, 'QuestProgress.bmd');
    const progress = existsSync(own) ? own : path.join(repository, DATA_FOLDERS[0], 'Local/QuestProgress.bmd');
    without.push(...collect(quests, readProgress(new Uint8Array(readFileSync(progress))), readWords(new Uint8Array(readFileSync(words))), texts));
  }
  return { quests, texts, without };
}

function main([command, file]) {
  const { quests, texts, without } = load();
  if (command === 'list') {
    for (const [text, places] of texts) console.log(`${[...places].join(', ')}\t${text}`);
    return 0;
  }
  const steps = new Set(quests.map((quest) => `${quest.group}/${quest.steps.join('/')}`));
  console.log(`${texts.size} texts of ${steps.size} different quests.`);
  for (const step of without) console.error(`No script: ${step}`);
  if (command !== 'check') return without.length ? 1 : 0;
  const faults = check(texts, JSON.parse(readFileSync(file, 'utf8')));
  for (const fault of faults) console.error(fault);
  console.log(`${faults.length} faults.`);
  return faults.length || without.length ? 1 : 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = main(process.argv.slice(2));
