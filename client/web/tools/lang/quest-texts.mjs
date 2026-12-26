// The texts of the quests which the server gives out and of the NPCs who offer them, each with its place, and a check of a translation of them.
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
/** HNMO's trial quests, whose words are in the clients' code and not in the game's files. */
const TRIAL_QUEST_TEXTS = 'client/src/source/GameLogic/Quests/TrialQuestTexts.h';
const PROGRESS_RECORD = 41;
const DIALOGUE_RECORD = 88;
const CLASS_QUESTS = 200;
/** The list of an NPC's quests: "Select a quest.", "There is no available quest." and the way back. */
const LIST_WORDS = [1501, 1502, 1007];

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

/** The monsters each quest in a C# source asks for, with the step which tells the player about them. */
export function killsOf(source) {
  const starts = [...source.matchAll(/\b(?:CreateQuest|EnsureQuest)\((?=[^;{]*?QuestNames\.)/g)].map((match) => match.index);
  const groups = source.match(/const \w+ \w+Group = \d+;/g)?.join('\n') ?? '';
  return starts.flatMap((start, i) => {
    const part = source.slice(start, starts[i + 1]), [quest] = questsOf(`${groups}\n${part}`);
    const step = Number(part.match(/QuestNames\.\w+\), *\w+, *\d+, *(\d+),/)?.[1]);
    const kills = [...part.matchAll(/WithMonsterKillRequirement\((\d+), (\d+),/g)].map(([, count, monster]) => ({ count: Number(count), monster: Number(monster) }));
    return quest && kills.length ? [{ place: `${quest.group}/${step}`, kills }] : [];
  });
}

/** The summaries and NPC texts of a translation which name another monster or number than the quest asks for. */
export function wrongKills(quests, texts, translation, monsterNames) {
  const faults = new Set();
  const byPlace = new Map([...texts].flatMap(([english, places]) => [...places].map((place) => [place, english])));
  for (const { place, kills } of quests) {
    for (const role of ['summary', 'npc']) {
      if (SHARED_SUMMARY.includes(`${place} ${role}`)) continue;
      const text = translation[byPlace.get(`${place} ${role}`)] ?? '';
      for (const { count, monster } of kills) {
        const name = monsterNames.get(monster);
        if (!text.toLowerCase().includes(`${count} ${name}`.toLowerCase())) faults.add(`${place} ${role}: the server asks for ${count} ${name}: ${text}`);
      }
    }
  }
  return [...faults];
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

/** Adds what the NPCs say before a quest is chosen (NPCDialogue.bmd: words, then ten pairs of answer and result). */
export function collectDialogues(file, words, texts = new Map()) {
  const add = (place, id) => {
    const text = words.get(id);
    if (text?.trim()) texts.set(text, (texts.get(text) ?? new Set()).add(place));
  };
  for (let at = 0; at + DIALOGUE_RECORD <= file.length; at += DIALOGUE_RECORD) {
    const view = new DataView(bux(file.slice(at, at + DIALOGUE_RECORD)).buffer), place = `${view.getUint16(2, true)}:${view.getUint16(0, true)}`;
    add(`${place} npc`, view.getInt32(4, true));
    for (let i = 0; i < 10; i++) add(`${place} answer ${i + 1}`, view.getInt32(8 + i * 8, true));
  }
  LIST_WORDS.forEach((id) => add(`list ${id}`, id));
  return texts;
}

/** Quest_eng.bmd: the names of the class change quests (the title of their window), by number. */
export function readClassQuestNames(file) {
  const names = new Map(), size = Math.floor(file.length / CLASS_QUESTS);
  for (let i = 0; i < CLASS_QUESTS; i++) {
    const name = bux(file.slice(i * size, i * size + 38)).subarray(6), end = name.indexOf(0);
    const text = new TextDecoder().decode(end < 0 ? name : name.subarray(0, end));
    if (text) names.set(i, text);
  }
  return names;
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

/** An English summary of the game with a wrong number: the server and the NPC's text say 30 Death Gorgons. The
 *  translation tells what the server asks for, which `wrongKills` checks. */
const WRONG_NUMBER = ['Go to the Lost Tower Level 7 and defeat 50 Death Knights and 50 Death Gorgons.'];
/** These two steps ask for 30 Poison Shadows, but share their summary with 15/42 and 15/44, which ask for 50. One text
 *  can't say both; the NPC's text and the list of the quest window say 30. */
const SHARED_SUMMARY = ['15/67 summary', '15/69 summary'];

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
      if (name === 'numbers' && WRONG_NUMBER.some((start) => english.startsWith(start))) continue;
      if (of(english).join(' ') !== of(text).join(' ')) faults.push(`${place}: other ${name}: ${english} => ${text}`);
    }
    if (text.split(';').some((line, i) => !line.trim() && english.split(';')[i]?.trim())) faults.push(`${place}: an empty line: ${text}`);
  }
  for (const english of Object.keys(translation)) if (!texts.has(english)) faults.push(`no quest shows: ${english}`);
  return faults;
}

/** All quests of the server and their texts in every data folder that is there. */
export function load(repository = REPOSITORY) {
  const sources = QUEST_FILES.map((file) => readFileSync(path.join(repository, SERVER, file), 'utf8'));
  const quests = sources.flatMap(questsOf), kills = sources.flatMap(killsOf);
  // The name which stands over the monster in the Vietnamese game.
  const { monsters } = JSON.parse(readFileSync(path.join(repository, DATA_FOLDERS[0], 'Monsters/Monsters.json'), 'utf8'));
  const monsterNames = new Map(monsters.flatMap(({ name, numbers }) => numbers.map(({ number }) => [number, name.vi || name.en])));
  const texts = new Map(), without = [];
  for (const folder of DATA_FOLDERS) {
    const local = path.join(repository, folder, 'Local'), words = path.join(local, 'Eng/QuestWords_eng.bmd');
    if (!existsSync(words)) continue;
    const own = path.join(local, 'QuestProgress.bmd');
    const progress = existsSync(own) ? own : path.join(repository, DATA_FOLDERS[0], 'Local/QuestProgress.bmd');
    const script = readWords(new Uint8Array(readFileSync(words)));
    without.push(...collect(quests, readProgress(new Uint8Array(readFileSync(progress))), script, texts));
    const classQuests = path.join(local, 'Eng/Quest_eng.bmd');
    if (existsSync(classQuests)) for (const [i, name] of readClassQuestNames(new Uint8Array(readFileSync(classQuests)))) texts.set(name, (texts.get(name) ?? new Set()).add(`class quest ${i} name`));
    const dialogue = path.join(local, 'NPCDialogue.bmd');
    collectDialogues(new Uint8Array(readFileSync(existsSync(dialogue) ? dialogue : path.join(repository, DATA_FOLDERS[0], 'Local/NPCDialogue.bmd'))), script, texts);
  }
  const trial = readFileSync(path.join(repository, TRIAL_QUEST_TEXTS), 'utf8').match(/TrialQuestWords\[\] = \{([^}]*)\}/)[1];
  for (const [, text] of trial.matchAll(/L"([^"]*)"/g)) texts.set(text, (texts.get(text) ?? new Set()).add('trial quest'));
  return { quests, texts, without, kills, monsterNames };
}

function main([command, file]) {
  const { quests, texts, without, kills, monsterNames } = load();
  if (command === 'list') {
    for (const [text, places] of texts) console.log(`${[...places].join(', ')}\t${text}`);
    return 0;
  }
  const steps = new Set(quests.map((quest) => `${quest.group}/${quest.steps.join('/')}`));
  console.log(`${texts.size} texts of ${steps.size} different quests.`);
  for (const step of without) console.error(`No script: ${step}`);
  if (command !== 'check') return without.length ? 1 : 0;
  const translation = JSON.parse(readFileSync(file, 'utf8'));
  const faults = [...check(texts, translation), ...wrongKills(kills, texts, translation, monsterNames)];
  for (const fault of faults) console.error(fault);
  console.log(`${faults.length} faults.`);
  return faults.length || without.length ? 1 : 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = main(process.argv.slice(2));
