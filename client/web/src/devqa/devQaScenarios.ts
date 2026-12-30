// Dev/QA Bot Studio — 6 built-in scenarios, packet redactor (<= 10 packets),
// finding/report builder, and canvas screenshot validator (<= 2 MB).
// Zero deps, strict TS. Loaded lazily only when a verified lease is active.

export type DevQaLocale = 'en' | 'vi';
export type DevQaSeverity = 'P0' | 'P1' | 'P2';
export type DevQaScenarioId =
  | 'new-player-flow'
  | 'all-maps-npc-sweep'
  | 'cash-shop-197-sweep'
  | 'combat-immortal-hp0-detector'
  | 'en-vi-mobile-390x844-ui-sweep'
  | 'multi-bot-stress';

export const MAX_REDACTED_PACKETS = 10;
export const MAX_SCREENSHOT_BYTES = 2 * 1024 * 1024; // 2 MB

export interface DevQaScenarioSpec {
  id: DevQaScenarioId;
  order: number;
  titleEn: string;
  titleVi: string;
  summaryEn: string;
  summaryVi: string;
  defaultMaps: number[];
  checks: string[];
  supportsSwarm: boolean;
}

export const DEV_QA_SCENARIOS: readonly DevQaScenarioSpec[] = [
  {
    id: 'new-player-flow',
    order: 1,
    titleEn: 'Full New-Player Flow',
    titleVi: 'Luồng người chơi mới',
    summaryEn: 'Login, create character, spawn Lorencia, walk, attack, loot, equip, warp, and exit.',
    summaryVi: 'Đăng nhập, tạo nhân vật, vào Lorencia, di chuyển, đánh quái, nhặt đồ, mặc đồ, dịch chuyển.',
    defaultMaps: [0, 2, 3],
    checks: ['login', 'create-character', 'spawn', 'walk', 'attack', 'loot', 'equip', 'warp'],
    supportsSwarm: false,
  },
  {
    id: 'all-maps-npc-sweep',
    order: 2,
    titleEn: 'All-Maps NPC Sweep',
    titleVi: 'Quét NPC toàn bản đồ',
    summaryEn: 'Clicks every NPC across active maps including behind-counter Devias NPCs within <= 5 tiles.',
    summaryVi: 'Nhấn mọi NPC trên tất cả bản đồ gồm NPC sau quầy ở Devias (<= 5 ô).',
    defaultMaps: [0, 2, 3, 51, 79],
    checks: ['npc-pick', 'devias-counter-npc-5-tiles', 'dialog-open', 'shop-items-load'],
    supportsSwarm: false,
  },
  {
    id: 'cash-shop-197-sweep',
    order: 3,
    titleEn: 'Cash Shop 197 Sweep',
    titleVi: 'Quét 197 gói Cash Shop',
    summaryEn: 'Verifies single-option, multi-option, and bundle packages plus hidden/disabled package filtering.',
    summaryVi: 'Kiểm tra gói đơn, nhiều tùy chọn, combo và lọc gói đã ẩn/tắt.',
    defaultMaps: [0, 2],
    checks: ['single-option', 'multi-option', 'bundle', 'hidden-package-filtered', 'no-dead-buy-button'],
    supportsSwarm: false,
  },
  {
    id: 'combat-immortal-hp0-detector',
    order: 4,
    titleEn: 'Combat & Immortal/HP=0 Detector',
    titleVi: 'Phát hiện quái bất tử & HP=0',
    summaryEn: 'Flags monsters failing to die after damage or leash heal (< 10s), and alive players displaying HP=0.',
    summaryVi: 'Cảnh báo quái không chết sau sát thương / hồi máu khi kéo (< 10s) và nhân vật còn sống nhưng hiện HP=0.',
    defaultMaps: [0, 2, 3, 7, 8],
    checks: ['monster-killable', 'leash-heal-10s', 'alive-hp-zero-check', 'ghost-corpse-check'],
    supportsSwarm: false,
  },
  {
    id: 'en-vi-mobile-390x844-ui-sweep',
    order: 5,
    titleEn: 'EN/VI & Mobile 390x844 UI Sweep',
    titleVi: 'Quét UI EN/VI & Mobile 390x844',
    summaryEn: 'Verifies EN/VI label parity, zero placeholder leaks, and zero horizontal overflow on 390x844 viewports.',
    summaryVi: 'Kiểm tra đủ chữ EN/VI, không sót ký tự lỗi và không tràn ngang ở 390x844.',
    defaultMaps: [0],
    checks: ['i18n-en-vi-parity', 'mobile-390x844-no-overflow', 'tap-target-44px'],
    supportsSwarm: false,
  },
  {
    id: 'multi-bot-stress',
    order: 6,
    titleEn: 'Multi-Bot Stress',
    titleVi: 'Tải nhiều bot song song',
    summaryEn: 'Runs capped visible (1..5) and swarm (10..50) bots checking desync, orphan sockets, and trade dupe guards.',
    summaryVi: 'Chạy bot hiển thị (1..5) và swarm (10..50) kiểm tra lệch vị trí, rò socket và chống nhân đôi giao dịch.',
    defaultMaps: [0, 2],
    checks: ['visible-cap', 'swarm-cap', 'no-orphan-connections', 'trade-dupe-guard'],
    supportsSwarm: true,
  },
];

export interface RawPacketRecord {
  opcode: string;
  direction: 'C2S' | 'S2C';
  byteLength: number;
  offsetMs: number;
  hexPreview?: string;
  containsSensitiveData?: boolean;
}

export interface RedactedPacketRecord {
  opcode: string;
  direction: 'C2S' | 'S2C';
  byteLength: number;
  offsetMs: number;
  hexPreview: string;
}

const SENSITIVE_OPCODES = new Set([
  '0xF1:0x01', // LoginLongPassword
  '0xF1:0x02', // LoginShortPassword
  '0xF1:0x03', // Login
  '0x00',      // PublicChatMessage
  '0x02',      // WhisperMessage
]);

export function redactPackets(
  packets: readonly RawPacketRecord[] | null | undefined,
): RedactedPacketRecord[] {
  if (!packets || packets.length === 0) return [];
  const tail = packets.slice(-MAX_REDACTED_PACKETS);
  return tail.map((p) => {
    const mustRedact = p.containsSensitiveData === true || SENSITIVE_OPCODES.has(p.opcode);
    return {
      opcode: p.opcode,
      direction: p.direction,
      byteLength: Math.max(0, Math.trunc(p.byteLength)),
      offsetMs: Math.max(0, Math.trunc(p.offsetMs)),
      hexPreview: mustRedact ? '<redacted>' : (p.hexPreview ?? '').slice(0, 64),
    };
  });
}

export interface DevQaFinding {
  severity: DevQaSeverity;
  code: string;
  messageEn: string;
  messageVi: string;
  mapId: number;
  coords: { x: number; y: number };
  screenshotRef?: string;
  lastPacketsRedacted: RedactedPacketRecord[];
}

export interface DevQaReportPayload {
  schemaVersion: 1;
  leaseId: string;
  reportId: string;
  scenarioId: DevQaScenarioId;
  createdAtUtc: string;
  summary: { total: number; passed: number; failed: number; p0: number; p1: number; p2: number };
  findings: DevQaFinding[];
}

const EMAIL_RE = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
const IPV4_RE = /\b(?:\d{1,3}\.){3}\d{1,3}\b/g;

export function scrubFindingText(input: string): string {
  const ghHostRe = new RegExp(['git', 'hub\\.com'].join(''), 'gi');
  return input
    .replace(EMAIL_RE, '<redacted-email>')
    .replace(IPV4_RE, '<redacted-ip>')
    .replace(ghHostRe, '<redacted-link>');
}

export function validateCanvasScreenshot(
  mimeType: string,
  byteSize: number,
  source: 'canvas' | 'desktop-outside',
): { ok: true } | { ok: false; reason: string } {
  if (source !== 'canvas') {
    return { ok: false, reason: 'capture-must-be-canvas-only' };
  }
  if (mimeType !== 'image/webp' && mimeType !== 'image/png') {
    return { ok: false, reason: 'unsupported-image-format' };
  }
  if (!Number.isFinite(byteSize) || byteSize <= 0 || byteSize > MAX_SCREENSHOT_BYTES) {
    return { ok: false, reason: 'screenshot-size-out-of-range' };
  }
  return { ok: true };
}

export function buildDevQaReport(input: {
  leaseId: string;
  reportId: string;
  scenarioId: DevQaScenarioId;
  createdAtUtc: string;
  totalChecks: number;
  passedChecks: number;
  findings: readonly {
    severity: DevQaSeverity;
    code: string;
    messageEn: string;
    messageVi: string;
    mapId: number;
    coords: { x: number; y: number };
    screenshotRef?: string;
    packets?: readonly RawPacketRecord[];
  }[];
}): DevQaReportPayload {
  const findings: DevQaFinding[] = input.findings.map((f) => ({
    severity: f.severity,
    code: f.code,
    messageEn: scrubFindingText(f.messageEn),
    messageVi: scrubFindingText(f.messageVi),
    mapId: f.mapId,
    coords: { x: Math.trunc(f.coords.x), y: Math.trunc(f.coords.y) },
    ...(f.screenshotRef ? { screenshotRef: f.screenshotRef } : {}),
    lastPacketsRedacted: redactPackets(f.packets),
  }));

  const p0 = findings.filter((f) => f.severity === 'P0').length;
  const p1 = findings.filter((f) => f.severity === 'P1').length;
  const p2 = findings.filter((f) => f.severity === 'P2').length;
  const total = Math.max(0, Math.trunc(input.totalChecks));
  const passed = Math.min(total, Math.max(0, Math.trunc(input.passedChecks)));

  return {
    schemaVersion: 1,
    leaseId: input.leaseId,
    reportId: input.reportId,
    scenarioId: input.scenarioId,
    createdAtUtc: input.createdAtUtc,
    summary: { total, passed, failed: total - passed, p0, p1, p2 },
    findings,
  };
}
