export interface HostProcessSample {
  cpuSeconds: number;
  ramMb: number;
}
export function sampleHostProcessStats(hostPid: string | undefined): HostProcessSample;
export function assertQ2BothRealmsReady(s6State: string | undefined, s9State: string | undefined): void;
export function assertPortClosed(host: string, port: number): Promise<void>;
export function assertPartyExpGain(expBefore: number, expAfter: number): void;
export function assertNoServerErrorsInLog(logText: string): void;
