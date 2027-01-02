// The NPC dialogue and quest windows, the game's own RML documents docked at the right edge like the desktop's:
//  - npc_dialogue.rml (CNPCDialogue, UI/NPCs/NPCDialogue.cpp): the NPC's words with paging, then its answers (or,
//    after "Accept a quest", the NPC's quests) with paging; an answer leads to another state or does what the
//    desktop does (901 AvailableQuestsRequest, 902 NpcBuffRequest, 903-907 the gens requests); a quest is chosen with
//    QuestSelectRequest.
//  - quest_progress.rml / quest_progress_etc.rml (CQuestProgress, CQuestProgressByEtc): a quest step's words, the
//    player's answers (QuestProceedRequest), or the requirements and rewards with the OK button
//    (QuestCompletionRequest).
//  - my_quest_info.rml (CMyQuestInfoWindow, T): the hero's quests, the selected one's summary, requirements and
//    rewards (QuestStateRequest), giving up (QuestCancelRequest after the question), the class change and
//    castle/temple tabs.
//  - npc_quest.rml (CNPCQuest): the class change quests' NPC window: the dialog pages and answers, the conditions with
//    the kill counts, the cost, "Proceed with quest" (LegacyQuestStateSetRequest).
// The quest state and the packets are game/quests.ts.

import { addWebStyle, compileArtSheet, openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { confirmInGame } from './confirmDialog.js';
import { localText } from '../i18n.js';
import { formatGold, goldTier } from './itemWindows.js';
import type { Connection } from '../net/connection.js';
import type { Item } from '../game/inventory.js';
import { itemName } from '../game/items.js';
import { loadTooltipData } from '../game/itemTooltip.js';
import { divideStringByPixel, loadQuestScripts, reduceStringByPixel, setMeasureFont, type Letters } from '../game/questData.js';
import { LEGACY_DIALOGS, type LegacyDialog } from '../game/legacyQuestDialog.generated.js';
import { QuestLog, formatText, monsterName, type QuestEvents, type QuestHero, type RewardRow } from '../game/quests.js';
import { fitElementLine, fittedDockTop, dockedRowScale, panelTextPx, textScale } from './nativeText.js';
import { dockedPanelWidth, isShortLandscape, placeSeasonNineDocked, SEASON_NINE_UNIT } from './seasonNineLayout.js';
import { isPlainKey, isTyping } from '../game/windowKeys.js';

const PANEL_WIDTH = 190, PANEL_HEIGHT = 429;
/** A phone held sideways: letters as small as the window makes them can't be read there. */
const SMALL_SCREEN = '(pointer: coarse) and (max-height: 520px)';
const READABLE_PX = 12;
/** With those letters six rows stand where the desktop has seven, and nine answers' rows where it has eleven. */
const smallScreen = (): boolean => matchMedia(SMALL_SCREEN).matches;
const NPC_LINES_MAX = 70;
const npcLinesPerPage = (): number => (smallScreen() ? 6 : 7);
const TALK_CSS = `@media ${SMALL_SCREEN} {
  .qp-npc-lines, .qp-answers, #npc_lines_container, #answers_container { line-height: 15px; }
  /* A long name of a quest goes on in a second line. */
  .qp-subject { left: 8px; width: calc(174px * var(--root-scale)); line-height: 12px; }
  .qp-npc-name { top: 62px; }
  #panel:not(.qp-etc) .qp-npc-lines { top: 76px; }
  .qp-btn-l, .qp-btn-r { top: 173px; }
  #panel.qp-etc .qp-btn-l, #panel.qp-etc .qp-btn-r { top: 170px; }
  .qp-player-words { margin-bottom: 15px; }
  .qp-answers { overflow: hidden auto; overscroll-behavior: contain; touch-action: pan-y; pointer-events: auto; max-height: calc(165px * var(--root-scale)); }
  #panel.qp-etc .qp-answers { max-height: calc(180px * var(--root-scale)); }
}
.qp-reward-list { overflow: hidden auto; overscroll-behavior: contain; touch-action: pan-y; pointer-events: auto; }`;

// The desktop's texts (Localization/Game.en.resx).
const T = {
  Close: 'Close', OK: 'OK', Exit: 'Exit', Quest: 'Quest', ChangeClass: 'Change Class', CastleTemple: 'Castle/Temple',
  StartQuest: 'Start Quest', GiveUpQuest: 'Give Up Quest', NoActiveQuests: 'There are no active quests.',
  GiveUp: 'If you give up, you will not be able to continue with this or any related quests. Do you really want to give up?',
  QuestUnfinished: 'Quest: Unfinished', QuestInProgress: 'Quest: In Progress', QuestCompleted: 'Quest: Completed',
  BloodCastle: 'Blood Castle', IllusionTemple: 'Illusion Temple', EntranceAllowed: 'Entrance is allowed for %d times',
  EnterPerDay: 'You may enter only %d times per day.', ProceedWithQuest: 'Proceed with quest', Cost: 'Cost',
  GainContribution: 'Contribution: %lu',
};

/** A docked RML window: opened on demand, placed at the right edge (`column` panels from it), scaled to the screen. */
class DockedDocument<M extends RmlModel & { text_px: number }> {
  doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private openEpoch = 0;
  private wanted = false;
  private reportedOpen = false;
  column = 0;
  dockRight: () => number = () => 0;
  dockTotalWidth: () => number = () => 0;
  onToggle: (open: boolean, widthPx: number) => void = () => undefined;
  /** The least size of the window's texts in screen pixels, where a window asks for one. */
  smallestText = (): number => (matchMedia(SMALL_SCREEN).matches ? READABLE_PX : 0);
  /** The letters its texts are cut into lines with: larger ones than the window's size gives, on a small screen. */
  get letters(): Letters | undefined {
    return matchMedia(SMALL_SCREEN).matches ? { px: this.model.text_px * textScale(), scale: dockedRowScale(PANEL_WIDTH, PANEL_HEIGHT) } : undefined;
  }
  /** A fresh document, before its first layout. */
  opened: (doc: RmlDocument) => void = () => undefined;

  constructor(private readonly name: string, readonly model: M, private readonly rootSelector = '#panel', private readonly parent: HTMLElement = document.body) {
    prepareDocument(name).catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('resize', () => this.place());
  }

  get isOpen(): boolean { return this.doc !== null; }
  get isWanted(): boolean { return this.wanted; }
  get dockedWidth(): number { return dockedPanelWidth(this.doc, PANEL_WIDTH); }

  async open(): Promise<void> {
    this.wanted = true;
    if (this.doc) { this.update(); return; }
    let run: Promise<void>;
    run = this.opening ??= (() => {
      const epoch = ++this.openEpoch;
      const p = (async () => {
        const doc = await openDocument(this.name, this.model, { parent: this.parent, scale: dockedRowScale(PANEL_WIDTH, PANEL_HEIGHT) });
        if (!this.wanted || epoch !== this.openEpoch || this.doc) { doc.close(); return; }
        this.doc = doc;
        doc.host.style.zIndex = '28';
        addWebStyle(doc, TALK_CSS);
        applyApprovedWindowLook(doc, 'quest', currentSeason());
        this.opened(doc);
        this.place();
        const root = doc.$(this.rootSelector);
        if (root) {
          // The themes leave pointer events to the game (the desktop does its hit tests in C++).
          root.style.pointerEvents = 'auto';
          root.addEventListener('pointerdown', (event) => event.stopPropagation());
          // The texts wrap at the font the theme draws them with.
          const family = getComputedStyle(doc.$('.sharp-text') ?? root).fontFamily;
          setMeasureFont(family);
          // Measured with another font, the first text ran over the frame.
          await document.fonts.load(`12px ${family}`).catch(() => []);
        }
        if (!this.wanted || epoch !== this.openEpoch || this.doc !== doc) {
          if (this.doc === doc) { this.doc.close(); this.doc = null; }
          else doc.close();
          return;
        }
        this.place();
        this.reportedOpen = true;
        this.onToggle(true, this.dockedWidth);
      })().finally(() => { if (this.opening === p) this.opening = null; });
      return p;
    })();
    await run;
  }

  close(): void {
    this.wanted = false;
    this.openEpoch++;
    this.opening = null;
    const wasReported = this.reportedOpen;
    this.reportedOpen = false;
    this.doc?.close();
    this.doc = null;
    if (wasReported) this.onToggle(false, 0);
  }

  update(): void {
    this.doc?.update();
    // A tab's whole name, smaller where it needs to be (target .text-fit when present so fitCentredLines keeps the smaller minimum).
    for (const tab of this.doc?.root.querySelectorAll<HTMLElement>('.tab-btn') ?? []) {
      const label = tab.querySelector<HTMLElement>('.text-fit') ?? tab;
      fitElementLine(label, tab.getBoundingClientRect().width || tab.clientWidth, 4);
    }
  }

  place(): void {
    if (!this.doc) return;
    const root = this.doc.$(this.rootSelector);
    if (!root) return;
    const width = this.dockedWidth;
    const right = this.dockRight() || this.column * width;
    const total = Math.max(right + width, this.dockTotalWidth());
    const frame = this.doc.seasonNine;
    if (frame) {
      const effective = placeSeasonNineDocked(this.doc, root, right, total);
      if (effective !== null) {
        const unit = frame.canvasDp ? 1 : SEASON_NINE_UNIT;
        const fitScale = isShortLandscape() ? 1 : dockedRowScale(total, frame.height * unit);
        this.model.text_px = panelTextPx(fitScale, this.doc.root);
        this.doc.update();
        return;
      }
    }
    const scale = dockedRowScale(total, PANEL_HEIGHT);
    this.doc.setScale(scale);
    Object.assign(root.style, {
      left: `${window.innerWidth - (right + width) * scale}px`, top: `${fittedDockTop(PANEL_HEIGHT, scale)}px`, transform: `scale(${scale})`, transformOrigin: 'left top',
    });
    this.model.text_px = Math.max(panelTextPx(scale, this.doc.root), this.smallestText());
    this.update();
  }

  /** The screen box of an element of the document (for item tooltips). */
  box(selector: string): { left: number; top: number; width: number; height: number } | null {
    const element = this.doc?.$(selector);
    if (!element) return null;
    const rect = element.getBoundingClientRect();
    return { left: rect.left, top: rect.top, width: rect.width, height: rect.height };
  }
}

export type QuestWindowKind = 'my_quest' | 'npc_dialogue' | 'quest_progress' | 'quest_progress_etc' | 'npc_quest';

export interface QuestWindowsOptions {
  connection: Connection;
  hero: QuestHero;
  message: (text: string) => void;
  /** HideAllGroupA / partial close rules: called before opening a quest window. */
  closeOthers?: (opening?: QuestWindowKind, fromPlayer?: boolean) => void;
  /** Reference px occupied to the right of `kind` (e.g. CharacterWindow width for `my_quest`). */
  dockRight?: (kind: QuestWindowKind) => number;
  /** Combined reference width of adjacent docked windows for narrow viewport scaling. */
  dockTotalWidth?: (kind: QuestWindowKind) => number;
  /** Notified whenever any quest window opens or closes (including closeAll & async aborts). */
  onDockedChange?: (kind: QuestWindowKind, open: boolean, widthPx: number) => void;
  /** A sound by the desktop's name (SOUND_CLICK01, SOUND_INTERFACE01). */
  sound?: (name: string) => void;
  /** Shows / hides an item's tooltip (a reward or requirement item clicked). */
  showItem?: (item: Item, box: { left: number; top: number; width: number; height: number }) => void;
  hideItem?: () => void;
}

// ---------------------------------------------------------------------------------------------------------------
// npc_dialogue.rml

const ND_WRAP = 160, ND_MAX_ANSWERS = 10;
/** An answer's rows, all answers' rows, and their pages. */
const answerLimits = () => (smallScreen() ? { perPage: 9, each: 4, rows: 84, pages: 12 } : { perPage: 11, each: 2, rows: 42, pages: 4 });

interface DialogueModel extends RmlModel {
  text_px: number; npc_name: string; npc_lines: { text: string }[]; npc_prev_enabled: boolean; npc_next_enabled: boolean;
  answers: { text: string; index: number }[]; ans_prev_enabled: boolean; ans_next_enabled: boolean; show_answers: boolean;
  show_contribute: boolean; contribute_text: string; exit_tooltip: string;
  npcdialogue_click_close: () => void; npcdialogue_npc_prev_page: () => void; npcdialogue_npc_next_page: () => void;
  npcdialogue_ans_prev_page: () => void; npcdialogue_ans_next_page: () => void; npcdialogue_select_answer: (index: number) => void;
}

class NpcDialogueWindow {
  readonly view: DockedDocument<DialogueModel>;
  private npcLines: string[] = [];
  private npcPage = 0;
  private maxNpcPage = 0;
  private showAnswers = false;
  private selTexts: string[][] = [];
  private selCount = 0;
  private selPage = 0;
  private maxSelPage = 0;
  private countPerPage: number[] = [];
  private questListMode = false;
  private dialogueState = 0;
  private questIndices: number[] = [];
  private canClick = false;
  contribution = 0;

  constructor(private readonly quests: QuestWindows) {
    this.view = new DockedDocument<DialogueModel>('npc_dialogue', {
      text_px: 12, npc_name: '', npc_lines: [], npc_prev_enabled: false, npc_next_enabled: false, answers: [], ans_prev_enabled: false,
      ans_next_enabled: false, show_answers: false, show_contribute: false, contribute_text: '', exit_tooltip: T.Close,
      npcdialogue_click_close: () => this.quests.hide(this),
      npcdialogue_npc_prev_page: () => { if (this.npcPage > 0) { this.npcPage--; this.quests.click(); this.sync(); } },
      npcdialogue_npc_next_page: () => {
        if (this.npcPage >= this.maxNpcPage) return;
        this.npcPage++;
        if (this.npcPage === this.maxNpcPage) this.showAnswers = true;
        this.quests.click();
        this.sync();
      },
      npcdialogue_ans_prev_page: () => { if (this.selPage > 0) { this.selPage--; this.quests.click(); this.sync(); } },
      npcdialogue_ans_next_page: () => { if (this.selPage < this.maxSelPage) { this.selPage++; this.quests.click(); this.sync(); } },
      npcdialogue_select_answer: (index) => this.selectAnswer(index),
    });
  }

  private get log(): QuestLog { return this.quests.log!; }

  /** ProcessOpening */
  async opening(): Promise<void> {
    this.questListMode = false;
    this.quests.sound('SOUND_INTERFACE01');
    await this.view.open();
    this.setContents(0);
  }

  /** ProcessClosing */
  closing(): void {
    this.dialogueState = 0;
    this.contribution = 0;
    this.questListMode = false;
    this.quests.closeNpc();
    this.quests.click();
  }

  private setContents(state: number): void {
    this.dialogueState = state;
    this.setNpcWords();
    this.setSelTexts();
    this.canClick = true;
    this.sync();
  }

  /** SetCurNPCWords */
  private setNpcWords(questListCount = 0): void {
    const text = this.questListMode ? this.log.words(questListCount > 0 ? 1501 : 1502) : this.log.npcDialogueWords(this.dialogueState);
    const lines = divideStringByPixel(localText(text ?? ''), ND_WRAP, NPC_LINES_MAX, true, this.view.letters);
    this.npcLines = lines;
    if (lines.length < 1) return;
    this.maxNpcPage = Math.floor((lines.length - 1) / npcLinesPerPage());
    this.showAnswers = this.maxNpcPage < 1;
    this.npcPage = 0;
  }

  /** SetCurSelTexts */
  private setSelTexts(): void {
    this.selTexts = [];
    let lineSum = 0, i = 0;
    for (; i < ND_MAX_ANSWERS; i++) {
      const answer = this.log.npcDialogueAnswer(this.dialogueState, i);
      if (answer === undefined) break;
      const lines = divideStringByPixel(`${i + 1}. ${localText(answer)}`, ND_WRAP, answerLimits().each, false, this.view.letters);
      this.selTexts.push(lines);
      lineSum += lines.length;
      if (lineSum >= answerLimits().rows) { i++; break; }
    }
    this.selCount = this.selTexts.length;
    this.calculatePages();
  }

  /** SetQuestListText */
  private setQuestListText(indices: number[]): void {
    this.questIndices = indices.slice(0, 20);
    this.selTexts = [];
    const count = this.questIndices.length + 1;
    let rows = 0;
    for (let i = 0; i < count; i++) {
      const text = i === count - 1 ? `${i + 1}. ${localText(this.log.words(1007) ?? '')}` : `${i + 1}. [Q]${localText(this.log.subject(this.questIndices[i]) ?? '')}`;
      const lines = divideStringByPixel(text, ND_WRAP, answerLimits().each, false, this.view.letters);
      this.selTexts.push(lines);
      rows += lines.length;
      if (rows > answerLimits().rows) break;
    }
    this.selCount = count;
    this.calculatePages();
  }

  /** CalculateSelTextMaxPage */
  private calculatePages(): void {
    this.selPage = 0;
    this.maxSelPage = 0;
    const { perPage, pages } = answerLimits();
    this.countPerPage = new Array<number>(pages).fill(0);
    const linesPerPage = new Array<number>(pages).fill(0);
    for (const entry of this.selTexts) {
      this.countPerPage[this.maxSelPage]++;
      linesPerPage[this.maxSelPage] += entry.length;
      if (linesPerPage[this.maxSelPage] > perPage) {
        this.countPerPage[this.maxSelPage]--;
        linesPerPage[this.maxSelPage] -= entry.length;
        if (++this.maxSelPage === pages) { this.maxSelPage--; break; }
        this.countPerPage[this.maxSelPage]++;
        linesPerPage[this.maxSelPage] += entry.length;
      }
    }
  }

  /** ProcessGensJoiningReceive / ProcessGensSecessionReceive / ProcessGensRewardReceive: the answer's state. */
  gensAnswered(state: number): void {
    if (this.view.isOpen) this.setContents(state);
  }

  /** ProcessQuestListReceive */
  questList(indices: number[]): void {
    if (!this.view.isOpen) return;
    this.questListMode = true;
    this.setNpcWords(indices.length);
    this.setQuestListText(indices);
    this.canClick = true;
    this.sync();
  }

  private selectAnswer(index: number): void {
    if (!this.showAnswers || !this.canClick || index < 0 || index >= this.selCount) return;
    this.canClick = false;
    this.quests.click();
    this.processResult(index + 1);
  }

  /** ProcessSelTextResult */
  private processResult(selected: number): void {
    if (this.questListMode) {
      if (selected === this.selCount) { this.questListMode = false; this.setContents(0); return; }
      this.log.sendQuest('QuestSelectRequest', this.questIndices[selected - 1], { SelectedTextIndex: selected });
      return;
    }
    const result = this.log.npcDialogueAnswerResult(this.dialogueState, selected - 1);
    if (result <= 900) { this.setContents(result); return; }
    switch (result) {
      case 901: this.log.send('AvailableQuestsRequest'); break;
      case 902: this.log.send('NpcBuffRequest'); this.quests.hide(this); break;
      case 903: this.log.send('GensJoinRequest', { GensType: 1 }); break;
      case 904: this.log.send('GensJoinRequest', { GensType: 2 }); break;
      case 905: this.log.send('GensLeaveRequest'); break;
      case 906: this.log.send('GensRewardRequest', { GensType: 1 }); break;
      case 907: this.log.send('GensRewardRequest', { GensType: 2 }); break;
      default: this.setContents(999);
    }
  }

  /** SyncRmlModel */
  sync(): void {
    const m = this.view.model;
    m.npc_name = this.log.npcName();
    m.npc_lines = this.npcLines.slice(this.npcPage * npcLinesPerPage(), (this.npcPage + 1) * npcLinesPerPage()).map((text) => ({ text }));
    m.npc_prev_enabled = this.npcPage > 0;
    m.npc_next_enabled = this.npcPage < this.maxNpcPage;
    m.show_answers = this.showAnswers;
    m.answers = [];
    if (this.showAnswers) {
      const start = this.countPerPage.slice(0, this.selPage).reduce((a, b) => a + b, 0);
      for (let i = 0; i < (this.countPerPage[this.selPage] ?? 0); i++) {
        const entry = this.selTexts[start + i];
        if (entry) m.answers.push({ text: entry.join('\n'), index: start + i });
      }
    }
    m.ans_prev_enabled = this.selPage > 0;
    m.ans_next_enabled = this.selPage < this.maxSelPage;
    // The gens banner: only at the own gens' NPC (543 Duprian, 544 Vanert).
    const npc = this.log.npcIndex, influence = this.quests.gensInfluence();
    m.show_contribute = (npc === 543 && influence === 1) || (npc === 544 && influence === 2);
    m.contribute_text = formatText(T.GainContribution, this.contribution);
    this.view.update();
  }
}

// ---------------------------------------------------------------------------------------------------------------
// quest_progress.rml / quest_progress_etc.rml

const QP_WRAP = 160;
type LowerView = 0 | 1 | 2; // NON_PLAYER_WORDS_MODE, PLAYER_WORDS_MODE, REQUEST_REWARD_MODE

interface RewardEntry { text: string; style: string; index: number; clickable: boolean }
interface ProgressModel extends RmlModel {
  text_px: number; subject: string; npc_name: string; player_name: string; npc_lines: { text: string }[]; prev_enabled: boolean; next_enabled: boolean;
  active_view: number; player_words_text: string; answers: { text: string; index: number }[]; reward_rows: RewardEntry[];
  request_complete: boolean; ok_label: string; exit_tooltip: string;
  [handler: string]: unknown;
}

class QuestProgressWindow {
  readonly view: DockedDocument<ProgressModel>;
  index = 0;
  private npcLines: string[] = [];
  private npcPage = 0;
  private maxNpcPage = 0;
  private lower: LowerView = 0;
  private requestComplete = false;
  private canClick = false;
  private rewardRows: RewardRow[] = [];
  private bands: ScrollBand[] = [];
  private shown = '';

  constructor(private readonly quests: QuestWindows, readonly byEtc: boolean) {
    const prefix = byEtc ? 'questprogressetc' : 'questprogress';
    this.view = new DockedDocument<ProgressModel>(byEtc ? 'quest_progress_etc' : 'quest_progress', {
      text_px: 12, subject: '', npc_name: '', player_name: '', npc_lines: [], prev_enabled: false, next_enabled: false, active_view: 0,
      player_words_text: '', answers: [], reward_rows: [], request_complete: false, ok_label: T.OK, exit_tooltip: T.Close,
      [`${prefix}_click_close`]: () => this.quests.hide(this),
      [`${prefix}_prev_page`]: () => { if (this.npcPage > 0) { this.npcPage--; this.quests.click(); this.sync(); } },
      [`${prefix}_next_page`]: () => {
        if (this.npcPage < this.maxNpcPage) this.npcPage++;
        else if (this.lower === 0) this.lower = 1;
        else return;
        this.quests.click();
        this.sync();
      },
      [`${prefix}_select_answer`]: (answer: number) => this.selectAnswer(answer),
      [`${prefix}_select_reward`]: (row: number) => this.selectReward(row),
      [`${prefix}_complete`]: () => this.complete(),
    });
    window.addEventListener('resize', () => this.sync());
    this.view.opened = (doc) => {
      this.shown = '';
      this.bands = scrollBands(doc, [['.qp-answers', SMALL_SCREEN], ['.qp-reward-list', '']]);
    };
  }

  private get log(): QuestLog { return this.quests.log!; }

  /** SetContents */
  setContents(index: number): void {
    if (!index) return;
    this.index = index;
    this.quests.hideItem();
    this.npcLines = divideStringByPixel(this.log.npcWords(index), QP_WRAP, NPC_LINES_MAX, true, this.view.letters);
    if (this.npcLines.length >= 1) { this.maxNpcPage = Math.floor((this.npcLines.length - 1) / npcLinesPerPage()); this.npcPage = 0; }
    this.canClick = true;
    if (this.log.answer(index, 0) !== undefined) {
      this.lower = 0;
    } else {
      const { rows, complete } = this.log.requestRewardRows(index);
      this.rewardRows = lineRows(rows, this.view.letters);
      this.requestComplete = complete;
      this.lower = 2;
    }
    this.sync();
  }

  enableComplete(enable: boolean): void { this.requestComplete = enable; this.sync(); }

  /** A quest's name has room for two rows on a small screen: a few English ones get smaller letters. */
  private fitSubject(): void {
    const subject = this.view.doc?.$('.qp-subject');
    if (!subject) return;
    subject.style.fontSize = '';
    if (!smallScreen()) return;
    const twoRows = 2 * parseFloat(getComputedStyle(subject).lineHeight) + 1;
    for (let px = this.view.model.text_px - 0.5; px >= 8 && subject.offsetHeight > twoRows; px -= 0.5) subject.style.fontSize = `calc(${px}px * var(--hnmo-text-scale, 1))`;
    const npcName = this.view.doc?.$('.qp-npc-name');
    const npcLines = this.view.doc?.$('#panel:not(.qp-etc) .qp-npc-lines');
    if (npcName) {
      npcName.style.top = '';
      if (npcLines) npcLines.style.top = '';
      const subjectBottom = subject.offsetTop + subject.offsetHeight;
      const minNpcTop = subjectBottom + 3;
      if (npcName.offsetTop < minNpcTop) {
        const shift = Math.ceil(minNpcTop - npcName.offsetTop);
        npcName.style.top = `${npcName.offsetTop + shift}px`;
        if (npcLines) npcLines.style.top = `${npcLines.offsetTop + shift}px`;
      }
    }
  }

  /** ProcessClosing */
  closing(): void {
    if (this.byEtc) this.log.removeEtc(this.index);
    this.index = 0;
    this.quests.hideItem();
    this.quests.closeNpc();
    this.quests.click();
  }

  private selectAnswer(answer: number): void {
    if (this.lower !== 1 || !this.canClick || answer < 0 || answer >= 5) return;
    this.log.sendQuest('QuestProceedRequest', this.index, { ProceedAction: answer + 1 });
    this.quests.click();
    this.canClick = false;
  }

  private selectReward(row: number): void {
    const item = this.rewardRows[row]?.item;
    if (item) this.quests.showItem(item, this.view.box('#reward_popup_anchor'));
    else this.quests.hideItem();
  }

  private complete(): void {
    if (!this.requestComplete || !this.canClick) return;
    this.log.sendQuest('QuestCompletionRequest', this.index);
    this.quests.click();
    this.canClick = false;
  }

  sync(): void {
    if (!this.index) return;
    const m = this.view.model;
    m.subject = this.log.subject(this.index) ?? '';
    m.npc_name = this.log.npcName();
    m.npc_lines = this.npcLines.slice(this.npcPage * npcLinesPerPage(), (this.npcPage + 1) * npcLinesPerPage()).map((text) => ({ text }));
    m.prev_enabled = this.npcPage > 0;
    m.next_enabled = this.npcPage < this.maxNpcPage || this.lower === 0;
    m.active_view = this.lower;
    m.player_name = this.quests.hero.name;
    m.player_words_text = this.lower === 1 ? localText(this.log.playerWords(this.index) ?? '').replaceAll(';', ' ') : '';
    m.answers = [];
    if (this.lower === 1) {
      for (let i = 0; i < 5; i++) {
        const answer = this.log.answer(this.index, i);
        if (answer === undefined) break;
        m.answers.push({ text: `${i + 1}.${localText(answer).replaceAll(';', ' ')}`, index: i });
      }
    }
    m.reward_rows = this.lower === 2 ? this.rewardRows.map((row, index) => ({ text: row.text, style: row.style, index, clickable: row.item !== null })) : [];
    m.request_complete = this.requestComplete;
    this.view.update();
    this.fitSubject();
    const shown = `${this.index}/${this.lower}`;
    if (this.view.isOpen) { fitBands(this.bands, shown !== this.shown); this.shown = shown; }
  }
}

// ---------------------------------------------------------------------------------------------------------------
// my_quest_info.rml

interface MyQuestModel extends RmlModel {
  text_px: number; active_tab: number; tab_quest_label: string; tab_jobchange_label: string; tab_castletemple_label: string;
  quest_list_empty: boolean; empty_quest_lines: { text: string }[]; quests: { text: string; index: number; selected: boolean }[];
  contents: RewardEntry[]; open_enabled: boolean; giveup_enabled: boolean; open_tooltip: string; giveup_tooltip: string; exit_tooltip: string;
  jobchange_title: string; jobchange_lines: { text: string }[]; jobchange_state_lines: { text: string }[];
  castle_title: string; castle_line0: string; castle_line1: string; temple_title: string; temple_line0: string; temple_line1: string;
  myquest_select_tab: (tab: number) => void; myquest_select_quest: (index: number) => void; myquest_select_content: (index: number) => void;
  myquest_click_open: () => void; myquest_click_giveup: () => void; myquest_click_exit: () => void;
}

class MyQuestWindow {
  readonly view: DockedDocument<MyQuestModel>;
  tab = 0;
  selected = 0;
  private contentRows: RewardRow[] = [];
  private bands: ScrollBand[] = [];
  private shownQuest = 0;

  constructor(private readonly quests: QuestWindows) {
    this.view = new DockedDocument<MyQuestModel>('my_quest_info', {
      text_px: 12, active_tab: 0, tab_quest_label: T.Quest, tab_jobchange_label: T.ChangeClass, tab_castletemple_label: T.CastleTemple,
      quest_list_empty: true, empty_quest_lines: [], quests: [], contents: [], open_enabled: false, giveup_enabled: false,
      open_tooltip: T.StartQuest, giveup_tooltip: T.GiveUpQuest, exit_tooltip: T.Exit, jobchange_title: '', jobchange_lines: [], jobchange_state_lines: [],
      castle_title: '', castle_line0: '', castle_line1: '', temple_title: '', temple_line0: '', temple_line1: '',
      myquest_select_tab: (tab) => this.selectTab(tab),
      myquest_select_quest: (index) => this.selectQuest(index >>> 0),
      myquest_select_content: (index) => {
        const item = this.contentRows[index]?.item;
        if (item) this.quests.showItem(item, this.view.box('#reward_popup_anchor')); else this.quests.hideItem();
      },
      myquest_click_open: () => {
        this.quests.click();
        if (!this.view.model.open_enabled) {
          this.quests.message(
            this.log.current.length === 0
              ? 'No active quest to open.'
              : (this.selected ? 'This quest is managed through its quest NPC.' : 'Select a quest from the list first.'),
          );
          return;
        }
        void this.quests.showProgress(this.selected, true, true);
      },
      myquest_click_giveup: () => {
        this.quests.click();
        if (!this.view.model.giveup_enabled) {
          this.quests.message(
            this.log.current.length === 0 ? 'No active quest to give up.' : 'Select a quest from the list first.',
          );
          return;
        }
        const index = this.selected;
        void confirmInGame(T.GiveUp).then((yes) => { if (yes) this.log.sendQuest('QuestCancelRequest', index); });
      },
      myquest_click_exit: () => this.quests.hide(this),
    });
    window.addEventListener('resize', () => this.sync());
    this.view.opened = (doc) => {
      addWebStyle(doc, SUMMARY_CSS);
      this.bands = scrollBands(doc, [['.quest-list', ''], ['.quest-contents', '']]);
    };
  }

  private get log(): QuestLog { return this.quests.log!; }

  /** OpenningProcess: the class change tab's page (ShowQuestPreviewWindow). */
  async opening(): Promise<void> {
    this.log.showQuestPreviewWindow();
    await this.view.open();
    this.sync();
  }

  /** ClosingProcess */
  closing(): void {
    this.unselect();
    this.quests.closeNpc();
    this.quests.click();
  }

  /** UnselectQuestList / SetCurQuestList */
  unselect(): void {
    this.selected = 0;
    this.contentRows = [];
    this.quests.hideItem();
    this.view.model.open_enabled = false;
    this.view.model.giveup_enabled = false;
    this.sync();
  }

  private selectTab(tab: number): void {
    if (tab < 0 || tab > 2) return;
    this.tab = tab;
    this.quests.click();
    if (tab === 2) {
      this.log.send('MiniGameEventCountRequest', { MiniGame: 2 }); // BloodCastle
      this.log.send('MiniGameEventCountRequest', { MiniGame: 3 }); // CursedTemple
    }
    this.sync();
  }

  private selectQuest(index: number): void {
    if (index === this.selected) return;
    this.quests.click();
    this.selected = index;
    this.view.model.open_enabled = this.log.isQuestByEtc(index);
    this.view.model.giveup_enabled = true;
    this.setSummary();
    this.log.sendQuest('QuestStateRequest', index);
    this.sync();
  }

  /** SetSelQuestSummary */
  private setSummary(): void {
    this.contentRows = [];
    this.quests.hideItem();
    if (!this.selected) return;
    this.contentRows.push(...lineRows([{ text: this.log.subject(this.selected) ?? '', style: 'subject', item: null }], this.view.letters));
    // The desktop shows eight lines, enough for its letters. On a phone they are larger beside the window; the box scrolls.
    for (const line of divideStringByPixel(this.log.summary(this.selected), this.view.letters ? 145 : 150, 30, true, this.view.letters)) this.contentRows.push({ text: line, style: 'summary', item: null });
  }

  /** SetSelQuestRequestReward */
  rewardChanged(): void {
    if (!this.selected || !this.log.isRequestRewardStep(this.selected)) return;
    this.setSummary();
    this.contentRows.push({ text: ' ', style: 'plain', item: null });
    this.contentRows.push(...lineRows(this.log.requestRewardRows(this.selected).rows, this.view.letters));
    this.sync();
  }

  sync(): void {
    if (!this.quests.log) return;
    const m = this.view.model;
    m.active_tab = this.tab;
    const list = this.log.current;
    m.quest_list_empty = list.length === 0;
    m.empty_quest_lines = list.length === 0 ? [{ text: T.NoActiveQuests }] : [];
    m.quests = list.map((index, i) => ({ text: reduceStringByPixel(`${i + 1}.${localText(this.log.subject(index) ?? '')}`, !this.view.letters ? 150 : index === this.selected ? 128 : 145, this.view.letters), index, selected: index === this.selected }));
    m.contents = this.contentRows.map((row, index) => ({ text: row.text, style: row.style, index, clickable: row.item !== null }));
    m.jobchange_lines = divideStringByPixel(this.log.dialogText(), 140, 15, false, this.view.letters).map((text) => ({ text }));
    if (!m.jobchange_title) m.jobchange_title = this.log.windowQuestTitle();
    if (this.tab === 1) {
      const state = this.log.windowQuestState();
      const text = state === QuestLog.LegacyState.ING ? T.QuestInProgress : state === QuestLog.LegacyState.END ? T.QuestCompleted : T.QuestUnfinished;
      m.jobchange_state_lines = divideStringByPixel(text, 140, 2, true, this.view.letters).map((line) => ({ text: line }));
    }
    if (this.tab === 2) {
      m.castle_title = T.BloodCastle;
      m.castle_line0 = formatText(T.EntranceAllowed, this.log.eventCountOf(2));
      m.castle_line1 = formatText(T.EnterPerDay, 6);
      m.temple_title = T.IllusionTemple;
      m.temple_line0 = formatText(T.EntranceAllowed, this.log.eventCountOf(3));
      m.temple_line1 = formatText(T.EnterPerDay, 6);
    }
    this.view.update();
    if (this.view.isOpen) fitBands(this.bands, this.selected !== this.shownQuest);
    this.shownQuest = this.selected;
  }
}

// ---------------------------------------------------------------------------------------------------------------
// npc_quest.rml

interface NpcQuestModel extends RmlModel {
  text_px: number; npc_name: string; show_quest_title: boolean; quest_title: string; show_conditions: boolean;
  conditions: { text: string; color: string }[]; complete_enabled: boolean; complete_label: string; show_cost: boolean; cost_label: string;
  cost_amount: string; cost_tier: string; message_lines: { text: string }[]; answers: { text: string; index: number }[]; exit_tooltip: string;
  npcquest_click_close: () => void; npcquest_select_answer: (index: number) => void; npcquest_complete: () => void;
}

/** A phone held sideways: the window fills the height, but its texts would be under 9 pixels high. */

const SCROLLING = ':is(.nq-message-line, .nq-answers, #conditions_anchor)';
/** There the texts are larger, and what no longer fits its band scrolls. Lengths are the window's own pixels. */
const SMALL_SCREEN_CSS = `@media ${SMALL_SCREEN} {
  #title { top: 14px; }
  .nq-quest-title { top: 45px; left: 9px; width: calc(172px * var(--root-scale)); line-height: 14px; }
  #nq_dialogue { top: 80px; --flow-h: 140px; line-height: 16px; }
  ${SCROLLING} { overflow: hidden auto; scrollbar-width: none; overscroll-behavior: contain; touch-action: pan-y; pointer-events: auto; }
  .nq-message-line { flex: 0 1 auto; min-height: 0; }
  .nq-answers { flex: none; max-height: 50%; }
  #nq_dialogue.answers-anchored .nq-answers { top: calc(152px * var(--root-scale)); max-height: calc(124px * var(--root-scale)); }
  .nq-answers { line-height: 19px; }
  #conditions_anchor { left: 30px; top: 236px; width: calc(152px * var(--root-scale)); max-height: calc(88px * var(--root-scale)); line-height: 15px; }
  .nq-condition-row { height: auto; }
  .nq-condition-text { box-sizing: border-box; padding-left: 6px; text-indent: -6px; }
}`;
const BAND_CSS = `
.scrolls { box-sizing: border-box; padding-right: 20px; scrollbar-width: none; }
.scrolls::-webkit-scrollbar { display: none; }
.scrolls > .quest-content-row, .scrolls > .qp-reward-row { white-space: nowrap; }
.nq-more.hidden { display: none; }
.nq-more { position: absolute; width: 18px; height: 16px; pointer-events: auto; cursor: pointer; }
.nq-more::after { content: ""; position: absolute; inset: -7px -5px; }`;
/** A quest's summary with what it asks for and gives: more rows than the box shows were hidden. */
const SUMMARY_CSS = `
.quest-list, .quest-contents { overflow: hidden auto; overscroll-behavior: contain; touch-action: pan-y; pointer-events: auto; }
#panel .quest-header-rail { position: absolute !important; left: 24px !important; right: 24px !important; top: 7px !important; width: auto !important; height: 22px !important; display: flex !important; align-items: center !important; justify-content: center !important; background: none !important; border: 0 !important; box-shadow: none !important; z-index: 5 !important; }
#panel .quest-header-rail .modern-header-text-px { position: static !important; width: 100% !important; display: flex !important; align-items: center !important; justify-content: center !important; }
#panel .quest-header-rail #title { position: static !important; left: auto !important; right: auto !important; top: auto !important; width: auto !important; text-align: center !important; justify-content: center !important; }
#panel .tab-row { display: flex !important; flex-direction: row !important; gap: 2px !important; width: 166px !important; box-sizing: border-box !important; background: none !important; border: 0 !important; box-shadow: none !important; }
#panel .tab-btn::before, #panel .tab-btn::after { display: none !important; }
#panel:not(.s9-frame) .tab-btn.sharp-text { position: absolute !important; top: 0 !important; height: calc(22px * var(--root-scale)) !important; line-height: calc(20px * var(--root-scale)) !important; box-sizing: border-box !important; overflow: hidden !important; padding: 0 !important; font-size: calc(7px * var(--root-scale)) !important; }
#panel:not(.s9-frame) #tab_quest.sharp-text { left: 0 !important; width: calc(46px * var(--root-scale)) !important; }
#panel:not(.s9-frame) #tab_jobchange.sharp-text { left: 48px !important; width: calc(56px * var(--root-scale)) !important; }
#panel:not(.s9-frame) #tab_castletemple.sharp-text { left: 106px !important; width: calc(60px * var(--root-scale)) !important; }
.tab-btn .text-fit { display: block; width: 100%; overflow: hidden; text-align: center; }
`;
/** The game's own scroll arrows, beside a text which goes on. */
const ARROW_PICTURES = `
@spritesheet nq-web-up { src: "../../../newui_Bt_scroll_up.jpg"; nq-up: 0px 0px 15px 13px; nq-up-down: 0px 26px 15px 13px; }
@spritesheet nq-web-down { src: "../../../newui_Bt_scroll_dn.jpg"; nq-down: 0px 0px 15px 13px; nq-down-down: 0px 26px 15px 13px; }`;
const ARROW_CSS = `
.nq-more-up { decorator: image(nq-up); }
.nq-more-up:active { decorator: image(nq-up-down); }
.nq-more-down { decorator: image(nq-down); }
.nq-more-down:active { decorator: image(nq-down-down); }`;

/** A text band which scrolls where its text doesn't fit: it shows whole lines only, with an arrow where the text goes on. */
class ScrollBand {
  private readonly up: HTMLElement;
  private readonly down: HTMLElement;

  constructor(private readonly root: HTMLElement, private readonly find: () => HTMLElement | null, private readonly media = '') {
    this.up = this.arrow('up', -1);
    this.down = this.arrow('down', 1);
  }

  private arrow(name: string, direction: number): HTMLElement {
    const element = document.createElement('div');
    element.className = `nq-more nq-more-${name} hidden`;
    element.addEventListener('click', () => {
      const box = this.find();
      box?.scrollBy({ top: direction * Math.max(this.line(box), box.clientHeight - this.line(box)), behavior: 'smooth' });
    });
    this.root.append(element);
    return element;
  }

  private line(box: HTMLElement): number {
    // The rows of the quest list, a quest's summary and its rewards are one line each, with a space around it.
    const row = box.matches('.quest-list, .quest-contents, .qp-reward-list') ? box.firstElementChild?.getBoundingClientRect().height ?? 0 : 0;
    return row * box.offsetHeight / (box.getBoundingClientRect().height || 1) || parseFloat(getComputedStyle(box).lineHeight) || 1;
  }

  fit(fromStart: boolean): void {
    const box = this.find();
    if (!box) return;
    box.classList.remove('scrolls');
    box.style.maxHeight = '';
    if (matchMedia(this.media).matches && box.offsetWidth && box.scrollHeight > box.clientHeight + 1) {
      box.classList.add('scrolls');
      box.style.maxHeight = `${Math.max(1, Math.floor(box.clientHeight / this.line(box))) * this.line(box)}px`;
    }
    if (fromStart) box.scrollTop = 0;
    box.onscroll = () => this.arrows();
    // A finger may stop between two lines.
    box.onscrollend = () => {
      if (box.scrollTop + box.clientHeight > box.scrollHeight - 2) return;
      const top = Math.round(box.scrollTop / this.line(box)) * this.line(box);
      if (Math.abs(top - box.scrollTop) > 1) box.scrollTo({ top, behavior: 'smooth' });
    };
  }

  /** After every band has its size, since one moves the other. */
  arrows(): void {
    const box = this.find();
    const scrolls = box?.classList.contains('scrolls') ?? false;
    this.up.classList.toggle('hidden', !scrolls || box!.scrollTop < 2);
    this.down.classList.toggle('hidden', !scrolls || box!.scrollTop + box!.clientHeight > box!.scrollHeight - 2);
    if (!scrolls) return;
    const outer = this.root.getBoundingClientRect(), inner = box!.getBoundingClientRect(), scale = outer.width / this.root.offsetWidth;
    const left = `${(inner.right - outer.left) / scale - 18}px`;
    Object.assign(this.up.style, { left, top: `${(inner.top - outer.top) / scale}px` });
    Object.assign(this.down.style, { left, top: `${(inner.bottom - outer.top) / scale - 16}px` });
  }
}

/** A row for each line of a longer row: a box which scrolls shows whole rows. */
function lineRows(rows: RewardRow[], letters?: Letters): RewardRow[] {
  return rows.flatMap((row) => {
    const lines = divideStringByPixel(row.text, letters ? 145 : 150, 4, false, letters);
    return lines.length < 2 ? [row] : lines.map((text) => ({ ...row, text }));
  });
}

/** The bands of a window's boxes ([selector, the screens they scroll on]) with the game's arrows. */
function scrollBands(doc: RmlDocument, boxes: [string, string][]): ScrollBand[] {
  addWebStyle(doc, BAND_CSS);
  compileArtSheet('npc_quest.rcss', ARROW_PICTURES, ARROW_CSS).then(({ css }) => addWebStyle(doc, css), (error: unknown) => console.warn('Interface', error));
  const root = doc.$('#panel') ?? doc.$('#content_root');
  return root ? boxes.map(([name, media]) => new ScrollBand(root, () => doc.$(name), media)) : [];
}
function fitBands(bands: ScrollBand[], fromStart: boolean): void {
  for (const band of bands) band.fit(fromStart);
  for (const band of bands) band.arrows();
}

const MET = 'rgba(223,191,103,255)', UNMET = 'rgba(255,30,30,255)';

class NpcQuestWindow {
  readonly view: DockedDocument<NpcQuestModel>;
  private completeEnabled = false;
  private shownText = '';
  private bands: ScrollBand[] = [];

  constructor(private readonly quests: QuestWindows) {
    this.view = new DockedDocument<NpcQuestModel>('npc_quest', {
      text_px: 12, npc_name: '', show_quest_title: true, quest_title: '', show_conditions: false, conditions: [], complete_enabled: false,
      complete_label: T.ProceedWithQuest, show_cost: false, cost_label: T.Cost, cost_amount: '', cost_tier: 'base', message_lines: [], answers: [],
      exit_tooltip: T.Close,
      npcquest_click_close: () => this.quests.hide(this),
      npcquest_select_answer: (index) => this.answer(index),
      npcquest_complete: () => {
        if (!this.log.beQuestItem() || !this.completeEnabled) return;
        this.log.setLegacyActive();
        this.quests.sound('SOUND_INTERFACE01');
      },
    }, '#content_root');
    window.addEventListener('resize', () => this.sync());
    // The window's font may come in after its first picture and break the lines elsewhere.
    document.fonts.addEventListener('loadingdone', () => this.fitBands(false));
    this.view.opened = (doc) => {
      this.shownText = '';
      addWebStyle(doc, SMALL_SCREEN_CSS);
      addWebStyle(doc, BAND_CSS);
      const root = doc.$('#content_root');
      if (root) this.bands = ['.nq-answers', '.nq-message-line', '#conditions_anchor'].map((name) => new ScrollBand(root, () => doc.$(name), SMALL_SCREEN));
      compileArtSheet('npc_quest.rcss', ARROW_PICTURES, ARROW_CSS).then(({ css }) => addWebStyle(doc, css), (error: unknown) => console.warn('Interface', error));
    };
  }

  private get log(): QuestLog { return this.quests.log!; }

  /** Now, and before the next picture once more: the Vietnamese words come in after the window's update. */
  private fitBands(fromStart: boolean): void {
    const fit = (start: boolean) => {
      for (const band of this.bands) band.fit(start);
      for (const band of this.bands) band.arrows();
    };
    fit(fromStart);
    requestAnimationFrame(() => fit(false));
  }

  /** ProcessOpening */
  async opening(): Promise<void> {
    this.log.showQuestNpcWindow();
    await this.view.open();
    this.sync();
  }

  closing(): void { this.quests.closeNpc(); }

  /** RmlClickAnswer: the answer's code (1 go on, 2 close, 3 start) and the page it leads to. */
  private answer(index: number): void {
    const dialog = this.quests.legacyDialog(this.log.dialogIndex);
    if (!dialog || index < 0 || index >= dialog.numAnswer) return;
    const code = dialog.answers[index].returnCode;
    let error = false;
    if (code === 1) error = this.log.processNextProgress();
    else if (code === 2) { this.quests.hide(this); }
    else if (code === 3) this.log.setLegacyActive();
    this.quests.sound('SOUND_INTERFACE01');
    const next = dialog.answers[index].link;
    if (next > 0 && !error) this.log.showDialogText(next);
    this.sync();
  }

  /** BuildConditionRows */
  private conditionRows(): { rows: { text: string; color: string }[]; complete: boolean } {
    const quest = this.log.currentLegacyQuest();
    const rows: { text: string; color: string }[] = [];
    let complete = true;
    if (!quest) return { rows, complete: false };
    for (let i = 0; i < quest.conditionCount; i++) {
      const act = quest.acts[i];
      if (!act.requestClass[this.log.legacyClassIndex]) continue;
      if (act.questType === QuestLog.LEGACY_ACT_ITEM) {
        const missing = this.log.findQuestItems(act.itemType * QuestLog.MAX_ITEM_INDEX + act.itemSubType, act.itemNum, act.itemLevel);
        if (missing) complete = false;
        const name = itemName(act.itemType, act.itemSubType) + (act.itemLevel ? ` +${act.itemLevel}` : '');
        rows.push({ text: `${name} x ${act.itemNum}`, color: missing ? UNMET : MET });
      } else if (act.questType === QuestLog.LEGACY_ACT_MONSTER) {
        let kills = this.log.killCount(act.itemType);
        const met = act.itemNum <= kills;
        if (met) kills = act.itemNum; else complete = false;
        rows.push({ text: `${monsterName(act.itemType)} x ${kills}/${act.itemNum}`, color: met ? MET : UNMET });
      }
    }
    return { rows, complete };
  }

  sync(): void {
    if (!this.view.isOpen) return;
    const m = this.view.model;
    const index = this.log.currQuestIndex;
    const state = this.log.legacyState(index);
    const quest = this.log.legacyQuests[index];
    const darkNpc = [3, 4, 6].includes(this.quests.hero.baseClass) && this.log.checkNpc;
    m.npc_name = monsterName((darkNpc ? this.log.legacyQuests[2] : quest)?.npcType ?? 0);
    m.show_quest_title = !darkNpc;
    m.quest_title = quest?.name ?? '';
    m.show_conditions = state === QuestLog.LegacyState.ING;
    if (m.show_conditions) {
      const { rows, complete } = this.conditionRows();
      this.completeEnabled = complete;
      m.conditions = rows;
      m.complete_enabled = complete;
    } else {
      this.completeEnabled = false;
    }
    m.show_cost = state === QuestLog.LegacyState.NO;
    m.cost_amount = formatGold(this.log.needZen);
    m.cost_tier = goldTier(this.log.needZen);
    // The window wraps both at its own width (npc_quest.rcss).
    m.message_lines = [{ text: this.log.dialogText() }];
    m.answers = this.log.dialogAnswers().map((text, index) => ({ text, index }));
    this.view.update();
    // Another page starts at its first line.
    const text = this.log.dialogText();
    this.fitBands(text !== this.shownText);
    this.shownText = text;
  }
}

// ---------------------------------------------------------------------------------------------------------------

type QuestWindow = NpcDialogueWindow | QuestProgressWindow | MyQuestWindow | NpcQuestWindow;

/** The quest windows and their packets; `handle` takes every packet (also the ones that came before it was made). */
export class QuestWindows implements QuestEvents {
  log: QuestLog | null = null;
  readonly ready: Promise<void>;
  private readonly dialogue: NpcDialogueWindow;
  private readonly progress: QuestProgressWindow;
  private readonly progressEtc: QuestProgressWindow;
  private readonly myQuest: MyQuestWindow;
  private readonly npcQuest: NpcQuestWindow;
  private readonly pending: Uint8Array[] = [];
  private openEpoch = 0;
  readonly hero: QuestHero;

  constructor(private readonly options: QuestWindowsOptions) {
    this.hero = options.hero;
    this.dialogue = new NpcDialogueWindow(this);
    this.progress = new QuestProgressWindow(this, false);
    this.progressEtc = new QuestProgressWindow(this, true);
    this.myQuest = new MyQuestWindow(this);
    this.npcQuest = new NpcQuestWindow(this);
    const wireView = (window: QuestWindow, kind: QuestWindowKind) => {
      window.view.dockRight = () => this.options.dockRight?.(kind) ?? 0;
      window.view.dockTotalWidth = () => this.options.dockTotalWidth?.(kind) ?? 0;
      window.view.onToggle = (open, width) => this.options.onDockedChange?.(kind, open, width);
    };
    wireView(this.dialogue, 'npc_dialogue');
    wireView(this.progress, 'quest_progress');
    wireView(this.progressEtc, 'quest_progress_etc');
    wireView(this.myQuest, 'my_quest');
    wireView(this.npcQuest, 'npc_quest');
    options.connection.onPacket((bytes) => this.handle(bytes));
    this.ready = Promise.all([loadQuestScripts(), loadTooltipData()]).then(([scripts]) => {
      this.log = new QuestLog(options.connection, scripts, options.hero, this);
      for (const bytes of this.pending.splice(0)) this.log.handle(bytes);
    }).catch((error: unknown) => console.warn('Quest data', error));
    window.addEventListener('keydown', (event) => {
      if (isTyping(event)) return;
      if (event.key === 'Escape') {
        const open = this.windows().find((w) => w.view.isOpen);
        if (open) this.hide(open);
      } else if (isPlainKey(event, 'T')) {
        event.preventDefault();
        this.toggleMyQuest();
      }
    });
  }

  /** Every packet; kept until the quest texts are loaded. */
  handle(bytes: Uint8Array): void {
    if (this.log) this.log.handle(bytes); else this.pending.push(bytes);
  }

  private windows(): QuestWindow[] { return [this.progressEtc, this.progress, this.dialogue, this.npcQuest, this.myQuest]; }

  // ---- helpers for the windows ----
  click(): void { this.sound('SOUND_CLICK01'); }
  sound(name: string): void { this.options.sound?.(name); }
  closeNpc(): void { this.options.connection.send('ClientToServer', 'CloseNpcRequest', {}); }
  showItem(item: Item, box: { left: number; top: number; width: number; height: number } | null): void { if (box) this.options.showItem?.(item, box); }
  hideItem(): void { this.options.hideItem?.(); }
  legacyDialog(index: number): LegacyDialog | undefined {
    const dialog = LEGACY_DIALOGS[index];
    if (!dialog) return undefined;
    return { ...dialog, text: localText(dialog.text), answers: dialog.answers.map((a) => ({ ...a, text: localText(a.text) })) };
  }

  private kindOf(window?: QuestWindow): QuestWindowKind | undefined {
    if (window === this.myQuest) return 'my_quest';
    if (window === this.dialogue) return 'npc_dialogue';
    if (window === this.progress) return 'quest_progress';
    if (window === this.progressEtc) return 'quest_progress_etc';
    if (window === this.npcQuest) return 'npc_quest';
    return undefined;
  }

  /** Hide(window): closes it with its closing process (CloseNpcRequest …). */
  hide(window: QuestWindow): void {
    const wasOpen = window.view.isOpen;
    this.openEpoch++;
    window.view.close();
    if (!wasOpen) return;
    window.closing();
    this.placeAll();
    this.questAlertChanged();
  }

  private windowOfKind(kind: QuestWindowKind): QuestWindow {
    switch (kind) {
      case 'my_quest': return this.myQuest;
      case 'npc_dialogue': return this.dialogue;
      case 'quest_progress': return this.progress;
      case 'quest_progress_etc': return this.progressEtc;
      case 'npc_quest': return this.npcQuest;
    }
  }

  isKindOpen(kind: QuestWindowKind): boolean { return this.windowOfKind(kind).view.isOpen; }

  /** @param fromPlayer another window took its place because the player opened it: the server's dialog ends as well */
  closeKind(kind: QuestWindowKind, fromPlayer = false): void {
    const window = this.windowOfKind(kind), view = window.view;
    if (!view.isOpen && !view.isWanted) return;
    this.openEpoch++;
    view.close();
    if (fromPlayer && window !== this.myQuest) this.closeNpc();
    this.hideItem();
    this.questAlertChanged();
  }

  dockedWidthOf(kind: QuestWindowKind): number { return this.windowOfKind(kind).view.dockedWidth; }

  /** Closes every quest document currently open (or pending async open), without ClosingProcess. */
  closeAll(except?: QuestWindowKind): void {
    this.openEpoch++;
    for (const window of this.windows()) {
      if (except !== undefined && this.kindOf(window) === except) continue;
      window.view.close();
    }
    this.hideItem();
    this.questAlertChanged();
  }

  /** HideAllGroupA: the other windows close without their closing process; only one quest window stays open. */
  private hideGroupA(except?: QuestWindow, fromPlayer = false): number {
    // Capture openEpoch AFTER closeOthers: RightDockCoordinator.willOpen closes other quest kinds via closeKind(), which bumps openEpoch.
    this.options.closeOthers?.(this.kindOf(except), fromPlayer);
    for (const window of this.windows()) if (window !== except) window.view.close();
    this.hideItem();
    this.questAlertChanged();
    return ++this.openEpoch;
  }

  place(): void { this.placeAll(); }

  private placeAll(): void {
    this.progressEtc.view.column = 0;
    for (const window of this.windows()) if (window.view.isOpen) window.view.place();
  }

  get isMyQuestOpen(): boolean { return this.myQuest.view.isOpen; }
  /** Whether the quest progress window of a quest waiting to be taken (quest_progress_etc) is open. */
  get isProgressEtcOpen(): boolean { return this.progressEtc.view.isOpen; }
  /** !IsQuestIndexByEtcListEmpty(): a quest waits to be taken (the Character button blinks). */
  get questAvailable(): boolean { return (this.log?.etcQuests.length ?? 0) > 0; }
  /** Told when questAvailable or isProgressEtcOpen may have changed (the HUD's Character button blink). */
  onQuestAlert: (() => void) | null = null;
  private questAlertChanged(): void { this.onQuestAlert?.(); }
  get isDialogueOpen(): boolean { return this.dialogue.view.isOpen; }

  /** T (HotKey.cpp) and the character window's quest button. */
  toggleMyQuest(): void {
    if (!this.log) return;
    if (this.myQuest.view.isOpen) this.hide(this.myQuest);
    else {
      const epoch = this.hideGroupA(this.myQuest, true);
      this.click();
      void this.myQuest.opening().then(() => {
        if (epoch !== this.openEpoch) {
          if (!this.myQuest.view.isWanted) this.myQuest.view.close();
          return;
        }
        this.placeAll();
      });
    }
  }

  // ---- QuestEvents ----
  openDialogue(contribution: number): void {
    if (this.dialogue.view.isOpen) return;
    const epoch = this.hideGroupA(this.dialogue);
    this.dialogue.contribution = contribution;
    void this.dialogue.opening().then(() => {
      if (epoch !== this.openEpoch && !this.dialogue.view.isWanted) this.dialogue.view.close();
    });
  }

  questList(indices: number[]): void { this.dialogue.questList(indices); }

  /** The hero's gens (Hero->m_byGensInfluence), set by the gens setup (ui/duelAndGens.ts). */
  gensInfluence: () => number = () => 0;
  /** GensJoinAnswered / GensLeaveAnswered / GensRewardAnswered: dropped when the dialogue has closed. */
  gensAnswered(state: number): void { this.dialogue.gensAnswered(state); }

  showProgress(index: number, byEtc: boolean, fromPlayer = false): Promise<void> {
    const window = byEtc ? this.progressEtc : this.progress;
    const epoch = this.hideGroupA(window, fromPlayer);
    if (window.view.isOpen) { window.setContents(index); this.placeAll(); return Promise.resolve(); }
    this.sound('SOUND_INTERFACE01');
    window.index = index;
    return window.view.open().then(() => {
      if (epoch !== this.openEpoch) {
        if (!window.view.isWanted) window.view.close();
        return;
      }
      window.setContents(index);
      this.placeAll();
      this.questAlertChanged();
    });
  }

  hideProgress(): void {
    for (const window of [this.progress, this.progressEtc]) if (window.view.isOpen) this.hide(window);
  }

  disableComplete(): void {
    if (this.progress.view.isOpen) this.progress.enableComplete(false);
    else if (this.progressEtc.view.isOpen) this.progressEtc.enableComplete(false);
  }

  etcListChanged(): void { this.questAlertChanged(); }

  questListChanged(): void {
    // SetCurQuestList: the selection goes.
    this.myQuest.unselect();
  }

  selectedRewardChanged(): void { this.myQuest.rewardChanged(); }

  showLegacyQuest(): void {
    // HideAll, then the NPC quest window.
    const epoch = this.hideGroupA(this.npcQuest);
    void this.npcQuest.opening().then(() => {
      if (epoch !== this.openEpoch && !this.npcQuest.view.isWanted) this.npcQuest.view.close();
    });
  }

  legacyChanged(): void { this.npcQuest.sync(); }

  questCountLimit(lines: readonly string[]): void {
    this.hideGroupA();
    void confirmInGame(lines.join('\n'));
  }

  message(text: string): void { this.options.message(text); }

  /** Which quest the dialogue shows and the hero's quests, for tests. */
  get state(): { npc: number; current: number[]; progress: number; progressEtc: number } {
    return { npc: this.log?.npcIndex ?? 0, current: [...(this.log?.current ?? [])], progress: this.progress.index, progressEtc: this.progressEtc.index };
  }
}
