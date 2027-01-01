// Lightweight RTT & packet-loss rolling telemetry helper for the HUD network quality indicator
// (zero dependencies, strict TypeScript).

export type NetworkQualityTier = 'good' | 'fair' | 'poor';

export const DEFAULT_WINDOW_SIZE = 20;
export const GOOD_RTT_MAX_EXCLUSIVE_MS = 80;
export const FAIR_RTT_MAX_INCLUSIVE_MS = 180;
export const PING_ECHO_GROUP = 0xF5;
export const PING_ECHO_SUBCODE = 0x86;
export const PING_ECHO_PACKET_LENGTH = 13;

/** Builds a 13-byte C2 00 0D F5 86 <uint64 LE nowMs> echo request matching desktop and server. */
export function buildPingEchoPacket(nowMs: number): Uint8Array {
  const pkt = new Uint8Array(PING_ECHO_PACKET_LENGTH);
  pkt[0] = 0xC2;
  pkt[1] = 0x00;
  pkt[2] = PING_ECHO_PACKET_LENGTH;
  pkt[3] = PING_ECHO_GROUP;
  pkt[4] = PING_ECHO_SUBCODE;
  const view = new DataView(pkt.buffer);
  view.setBigUint64(5, BigInt(Math.max(0, Math.floor(nowMs))), true);
  return pkt;
}

/** Parses an F5 86 echo reply and returns round-trip time in ms, or null if malformed/stale. */
export function parsePingEchoPacket(bytes: Uint8Array, nowMs: number): number | null {
  if (bytes.length < PING_ECHO_PACKET_LENGTH ||
      bytes[0] !== 0xC2 || bytes[3] !== PING_ECHO_GROUP || bytes[4] !== PING_ECHO_SUBCODE) {
    return null;
  }
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const sentMs = Number(view.getBigUint64(5, true));
  const rtt = Math.round(nowMs - sentMs);
  if (!Number.isFinite(rtt) || sentMs <= 0 || rtt < 0 || rtt > 60000) return null;
  return rtt;
}

export interface NetworkQualitySnapshot {
  connected: boolean;
  sampleCount: number;
  medianRttMs: number | null;
  p95RttMs: number | null;
  packetLossPercent: number;
  tier: NetworkQualityTier;
  tooltipEn: string;
  tooltipVi: string;
}

const TIER_LABELS = {
  en: {
    good: 'Good',
    fair: 'Fair',
    poor: 'Poor',
    disconnected: 'Disconnected',
  },
  vi: {
    good: 'Tốt',
    fair: 'Trung bình',
    poor: 'Kém',
    disconnected: 'Mất kết nối',
  },
} as const;

export function classifyRttTier(rttMs: number | null, connected = true): NetworkQualityTier {
  if (!connected || rttMs === null || !Number.isFinite(rttMs) || rttMs < 0) return 'poor';
  if (rttMs < GOOD_RTT_MAX_EXCLUSIVE_MS) return 'good';
  if (rttMs <= FAIR_RTT_MAX_INCLUSIVE_MS) return 'fair';
  return 'poor';
}

function percentile(sorted: number[], p: number): number {
  if (sorted.length === 0) return 0;
  if (sorted.length === 1) return sorted[0];
  const index = Math.min(sorted.length - 1, Math.max(0, Math.ceil((p / 100) * sorted.length) - 1));
  return sorted[index];
}

export class NetworkQualityTracker {
  private readonly windowSize: number;
  // Each entry is a finite RTT in ms, or null for a dropped/timed-out probe.
  private samples: Array<number | null> = [];
  private connected = false;

  constructor(windowSize = DEFAULT_WINDOW_SIZE) {
    this.windowSize = Math.max(1, Math.floor(windowSize));
  }

  setConnected(connected: boolean): void {
    this.connected = connected;
  }

  recordPing(rttMs: number): void {
    if (!Number.isFinite(rttMs) || rttMs < 0) return;
    this.connected = true;
    this.pushSample(Math.round(rttMs));
  }

  recordLoss(): void {
    this.pushSample(null);
  }

  reset(): void {
    this.samples = [];
    this.connected = false;
  }

  getSnapshot(): NetworkQualitySnapshot {
    const rtts = this.samples.filter((s): s is number => s !== null).sort((a, b) => a - b);
    const lost = this.samples.length - rtts.length;
    const packetLossPercent = this.samples.length === 0
      ? 0
      : Math.round((lost / this.samples.length) * 100);

    const medianRttMs = rtts.length === 0 ? null : percentile(rtts, 50);
    const p95RttMs = rtts.length === 0 ? null : percentile(rtts, 95);
    const tier = classifyRttTier(medianRttMs, this.connected);

    if (!this.connected) {
      return {
        connected: false,
        sampleCount: this.samples.length,
        medianRttMs,
        p95RttMs,
        packetLossPercent,
        tier: 'poor',
        tooltipEn: TIER_LABELS.en.disconnected,
        tooltipVi: TIER_LABELS.vi.disconnected,
      };
    }

    const medText = medianRttMs === null ? '--' : `${medianRttMs}ms`;
    const p95Text = p95RttMs === null ? '--' : `${p95RttMs}ms`;
    return {
      connected: true,
      sampleCount: this.samples.length,
      medianRttMs,
      p95RttMs,
      packetLossPercent,
      tier,
      tooltipEn: `${TIER_LABELS.en[tier]} · Ping ${medText} (P95 ${p95Text}, loss ${packetLossPercent}%)`,
      tooltipVi: `${TIER_LABELS.vi[tier]} · Ping ${medText} (P95 ${p95Text}, mất gói ${packetLossPercent}%)`,
    };
  }

  private pushSample(sample: number | null): void {
    this.samples.push(sample);
    if (this.samples.length > this.windowSize) {
      this.samples.splice(0, this.samples.length - this.windowSize);
    }
  }
}
