export interface HostProcessSample {
  cpuSeconds: number;
  ramMb: number;
}
export interface GridCell {
  x: number;
  y: number;
}
export interface SoakHuntingSpotPlan {
  mode: 'safe-zone-anchor' | 'protected-field-fallback';
  hunterCell: GridCell;
  memberSafeCell: GridCell;
  hasLivingMobInSafeRange: boolean;
}
export interface IdleMemberSafetyState {
  inSafeZone: boolean;
  dead: boolean;
  hp?: number;
  maxHp?: number;
  autoPlayActive?: boolean;
  useHealPotion?: boolean;
  potionThreshold?: number;
}
export interface IdleMemberSafetyResult {
  safe: boolean;
  reason: string;
}

export const TERRAIN_SIZE: number;
export const TERRAIN_FLAG_SAFEZONE: number;
export const TERRAIN_FLAG_NOMOVE: number;
export const TERRAIN_FLAG_NOGROUND: number;
export const DEFAULT_PARTY_INFO_RANGE: number;
export const DEFAULT_BUCKET_SIZE: number;

export function sampleHostProcessStats(hostPid: string | undefined): HostProcessSample;
export function assertQ2BothRealmsReady(s6State: string | undefined, s9State: string | undefined): void;
export function assertPortClosed(host: string, port: number): Promise<void>;
export function assertPartyExpGain(expBefore: number, expAfter: number): void;
export function assertNoServerErrorsInLog(logText: string): void;
export function captureLogWatermarks(logDir: string): Map<string, number>;
export function readLogSliceSinceWatermark(filePath: string, prevByteSize?: number): string;
export function assertNoNewServerErrorsInLogDir(logDir: string, logWatermarkByFile: Map<string, number>): void;
export function isWalkableCell(flags: ArrayLike<number> | null | undefined, cell: GridCell, mapSize?: number): boolean;
export function isWalkableSafeZoneCell(flags: ArrayLike<number> | null | undefined, cell: GridCell, mapSize?: number): boolean;
export function isWithinPartyExpRange(
  hunterCell: GridCell,
  memberCell: GridCell,
  infoRange?: number,
  bucketSize?: number,
  mapSize?: number,
): boolean;
export function findNearestWalkableSafeZoneCell(
  flags: ArrayLike<number> | null | undefined,
  referenceCell: GridCell,
  options?: { mapSize?: number; maxRadius?: number },
): GridCell | null;
export function findBestSoakHuntingSpot(options: {
  flags: ArrayLike<number> | null | undefined;
  monsterCells?: GridCell[];
  gateHunterCandidates?: GridCell[];
  infoRange?: number;
  bucketSize?: number;
  mapSize?: number;
}): SoakHuntingSpotPlan;
export function assessIdleMemberSafety(state: IdleMemberSafetyState): IdleMemberSafetyResult;
export function assertIdleMemberSafe(state: IdleMemberSafetyState): void;
