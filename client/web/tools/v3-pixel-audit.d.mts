export interface PixelAuditOptions {
  maxBlackRatio?: number;
  maxMagentaRatio?: number;
  maxWhiteRatio?: number;
  minBlackBlockCells?: number;
}

export interface PixelAuditResult {
  ok: boolean;
  blackRatio: number;
  magentaRatio: number;
  whiteRatio: number;
  largestBlackBlockCells: number;
  issues: string[];
}

export interface ContactSheetTile {
  path: string;
  label: string;
}

export interface ContactSheetOptions {
  cols?: number;
  thumbWidth?: number;
  thumbHeight?: number;
}

export interface GridCell {
  x: number;
  y: number;
}

export interface WalkStartSnapshot {
  hasOnline: boolean;
  cell: GridCell | null;
  isWalking: boolean;
  hasGoal: boolean;
  walkStarted: boolean | null;
}

export interface WalkProgressSnapshot {
  cell: GridCell | null;
  isWalking: boolean;
  hasGoal: boolean;
  changingMap: boolean;
}

export interface WalkDriver {
  startWalk(target: GridCell): Promise<WalkStartSnapshot>;
  readState(): Promise<WalkProgressSnapshot>;
  sleep(ms: number): Promise<void>;
}

export interface WalkWaitOptions {
  tolerance?: number;
  timeoutMs?: number;
  pollIntervalMs?: number;
  label?: string;
}

export interface WalkArrivalResult {
  arrivedAt: GridCell;
  distance: number;
  alreadyAtTarget: boolean;
}

export interface WindowStateSnapshot {
  doc: string;
  exists: boolean;
  visible: boolean;
  reason: string;
  rect?: { width: number; height: number } | null;
}

export interface WindowSweepStep {
  key: string;
  doc: string;
  closeKey?: string;
  requireDetached?: boolean;
}

export interface WindowSweepDriver {
  inspectWindow(doc: string): Promise<WindowStateSnapshot>;
  inspectAnyOpen(docs: readonly string[]): Promise<WindowStateSnapshot | null>;
  pressKey(key: string): Promise<void>;
  afterOpen?: () => Promise<void>;
  sleep(ms: number): Promise<void>;
}

export interface WindowSweepOptions {
  openTimeoutMs?: number;
  closeTimeoutMs?: number;
  pollIntervalMs?: number;
  docsToEnsureClosed?: readonly string[];
}

export interface WindowSweepResult {
  doc: string;
  opened: boolean;
  closed: boolean;
  rect: { width: number; height: number } | null;
}

export const DEFAULT_WALK_TOLERANCE: number;

export function analyzeRgbaFrame(
  data: Uint8Array | Buffer,
  width: number,
  height: number,
  options?: PixelAuditOptions,
): PixelAuditResult;

export function analyzePngFile(filePath: string, options?: PixelAuditOptions): Promise<PixelAuditResult>;

export function buildContactSheet(
  tiles: readonly ContactSheetTile[],
  outPath: string,
  options?: ContactSheetOptions,
): Promise<void>;

export function chebyshevDistance(a: GridCell, b: GridCell): number;

export function evaluateWalkStart(
  snapshot: WalkStartSnapshot,
  target: GridCell,
): { status: 'already-arrived' | 'started' | 'failed'; reason?: string };

export function evaluateWalkProgress(
  snapshot: WalkProgressSnapshot,
  target: GridCell,
  tolerance?: number,
): { status: 'arrived' | 'walking' | 'failed'; distance: number; reason?: string };

export function walkAndWait(
  driver: WalkDriver,
  target: GridCell,
  options?: WalkWaitOptions,
): Promise<WalkArrivalResult>;

export function sweepWindowCycle(
  driver: WindowSweepDriver,
  step: WindowSweepStep,
  onVisible: (step: WindowSweepStep) => Promise<void>,
  options?: WindowSweepOptions,
): Promise<WindowSweepResult>;
