export const FOUR_REALMS: string[];

export function runTcpChurnAndSlowlorisFlood(options: {
  host?: string;
  port: number;
  churnCount?: number;
  slowlorisCount?: number;
  slowlorisHoldMs?: number;
  bridgeProxyIp?: string | null;
  targetGamePort?: number | null;
}): Promise<{
  port: number;
  churnCount: number;
  churnAccepted: number;
  churnRejectedOrReset: number;
  slowlorisCount: number;
  slowOpened: number;
}>;

export function runHttpEdgeBurst(options: {
  url: string;
  burstCount?: number;
  concurrency?: number;
  headers?: Record<string, string>;
}): Promise<{
  ok2xx: number;
  auth401or403: number;
  limited429: number;
  server5xx: number;
  transportErr: number;
}>;

export function assertBoundedRamGrowth(
  baselineRamMb: number,
  afterRamMb: number,
  options?: { maxGrowthPercent?: number; floorMb?: number },
): void;

export function assertEnabledRealmsRunning(
  summary: { seasons?: Array<{ key?: string; realm?: string; enabled?: boolean; running?: boolean }> } | null | undefined,
  expectedRealms?: string[],
): string[];
