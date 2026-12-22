export const FOUR_REALMS: readonly ['s6', 's9', 'arena', 'classic'];

export function parseExpectedRealms(raw: string | undefined): string[];

export function assertLoopbackHttpUrl(rawUrl: string, label?: string): string;

export function loopbackHubOrOff(inherited: string | undefined): string;

export function runTcpChurnAndSlowlorisFlood(options: {
  host?: string;
  port: number;
  churnCount?: number;
  slowlorisCount?: number;
  slowlorisHoldMs?: number;
  bridgeProxyIp?: string | null;
  churnProxyIp?: string | null;
  slowlorisProxyIp?: string | null;
  targetGamePort?: number | null;
}): Promise<{
  port: number;
  churnCount: number;
  churnAccepted: number;
  churnRejectedOrReset: number;
  slowlorisCount: number;
  slowOpened: number;
}>;

export function probeConnectServerHello(options: {
  host?: string;
  port: number;
  bridgeProxyIp?: string | null;
  targetGamePort?: number | null;
  timeoutMs?: number;
}): Promise<Buffer>;

export function runHttpEdgeBurst(options: {
  url: string;
  burstCount?: number;
  concurrency?: number;
  headers?: Record<string, string>;
  timeoutMs?: number;
}): Promise<{
  ok2xx: number;
  auth401or403: number;
  limited429: number;
  server5xx: number;
  otherStatus: number;
  transportErr: number;
}>;

export function assertBoundedRamGrowth(
  baselineRamMb: number,
  afterRamMb: number,
  options?: { maxGrowthPercent?: number; floorMb?: number },
): void;

export function assertEnabledRealmsRunning(
  summary: { realmStatuses?: Array<{ season?: string; enabled?: boolean; running?: boolean }> } | null | undefined,
  expectedRealms?: readonly string[],
): string[];
