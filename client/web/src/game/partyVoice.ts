// Item 35: Opt-in peer-to-peer WebRTC party voice chat (web side).
// Design approved in HNMspare#7 (8267975041):
//   - Host switch OFF by default across all four seasons; empty STUN list = same-network (LAN) only.
//   - NO TURN in this version (no paid relay, no Hub involvement).
//   - Per-session opt-in only (never auto-joins on reload); plain IP disclosure shown before mic prompt.
//   - HTTPS required for microphone (clear EN/VI message on insecure http:// origins).
//   - Push-to-talk default on Backquote (`) because 'B' is reserved in window-keys.test.mjs; never while typing.
//   - Volume clamped strictly to 0..100 % (0..1.0), self mute, deafen, per-member mute.
//   - Signaling messages enforce size limit (8 KB), rate limit (20/s), and same-party drop on leave.

export const PARTY_VOICE_DEFAULT_PTT_CODE = 'Backquote';
export const PARTY_VOICE_MAX_SIGNAL_BYTES = 8192;
export const PARTY_VOICE_SIGNALS_PER_SEC = 20;
export const PARTY_VOICE_SIGNAL_BURST = 60;
export const PARTY_VOICE_ICE_TIMEOUT_MS = 8000;
export const PARTY_VOICE_MAX_PEERS = 4; // 5-player party mesh

export type PartyVoiceSignalKind = 'join' | 'offer-request' | 'leave' | 'offer' | 'answer' | 'ice';

export interface PartyVoiceSignal {
  kind: PartyVoiceSignalKind;
  from: string;
  to?: string;
  sdp?: string;
  candidate?: RTCIceCandidateInit;
}

export interface PartyVoiceHostConfig {
  /** Master host switch (OFF by default across all four seasons). */
  enabled: boolean;
  /** Host-configured STUN URLs (empty = LAN-only host candidates). No TURN supported in v1. */
  stunUrls: readonly string[];
}

export const DEFAULT_PARTY_VOICE_HOST_CONFIG: PartyVoiceHostConfig = Object.freeze({
  enabled: false,
  stunUrls: Object.freeze([]),
});

export type PeerLinkState = 'connecting' | 'connected' | 'failed' | 'closed';

export interface PartyVoicePeerStatus {
  name: string;
  state: PeerLinkState;
  muted: boolean;
  volume: number; // 0..1 (0..100 %)
}

export const PARTY_VOICE_TEXT = Object.freeze({
  joinLabel: { en: 'Join party voice', vi: 'Vào voice chat party' },
  leaveLabel: { en: 'Leave voice', vi: 'Rời voice chat' },
  ipDisclosure: {
    en: 'Direct voice shares your IP address with your party members. Audio is not recorded.',
    vi: 'Voice chat trực tiếp sẽ chia sẻ địa chỉ IP của bạn với các thành viên trong party. Âm thanh không được ghi lại.',
  },
  httpsRequired: {
    en: 'Microphone requires HTTPS. Voice chat is unavailable on plain http:// addresses.',
    vi: 'Micrô cần kết nối HTTPS. Voice chat không khả dụng trên địa chỉ http:// thường.',
  },
  hostDisabled: {
    en: 'Party voice chat is turned off by this server host.',
    vi: 'Host đang tắt voice chat trong party.',
  },
  pttHint: {
    en: 'Hold ` (Backquote) to talk',
    vi: 'Giữ phím ` để nói',
  },
  noDirectLink: {
    en: 'No direct link',
    vi: 'Không kết nối trực tiếp được',
  },
  muteSelf: { en: 'Mute mic', vi: 'Tắt mic' },
  unmuteSelf: { en: 'Unmute mic', vi: 'Bật mic' },
  deafen: { en: 'Deafen', vi: 'Tắt nghe tất cả' },
  undeafen: { en: 'Undeafen', vi: 'Bật nghe' },
  holdToTalk: { en: 'Hold to talk', vi: 'Giữ để nói' },
});

/** True on HTTPS or loopback (localhost / 127.0.0.1 / [::1]) where browsers allow getUserMedia. */
export function isSecureOriginForMic(locationLike?: Pick<Location, 'protocol' | 'hostname'> | null): boolean {
  const loc = locationLike ?? (typeof window !== 'undefined' ? window.location : null);
  if (!loc) return false;
  if (loc.protocol === 'https:') return true;
  const host = loc.hostname.toLowerCase();
  return host === 'localhost' || host === '127.0.0.1' || host === '[::1]';
}

/** Keeps only valid stun: URLs (explicitly excludes turn:/turns: per v1 spec). */
export function sanitizeStunUrls(raw: readonly string[] | null | undefined): string[] {
  if (!raw?.length) return [];
  const out: string[] = [];
  for (const entry of raw) {
    const trimmed = String(entry ?? '').trim();
    if (!trimmed.toLowerCase().startsWith('stun:')) continue;
    if (!out.includes(trimmed)) out.push(trimmed);
  }
  return out;
}

/** Clamps volume strictly to 0..1 (0..100 %). */
export function clampVoiceVolume(value: number): number {
  if (!Number.isFinite(value)) return 1;
  return Math.max(0, Math.min(1, value));
}

/** Validates an incoming/outgoing signaling payload size and shape. */
export function validateSignal(signal: unknown): PartyVoiceSignal | null {
  if (!signal || typeof signal !== 'object') return null;
  let encoded = '';
  try {
    encoded = JSON.stringify(signal);
  } catch {
    return null;
  }
  if (encoded.length === 0 || encoded.length > PARTY_VOICE_MAX_SIGNAL_BYTES) return null;
  const s = signal as Partial<PartyVoiceSignal>;
  if (s.kind !== 'join' && s.kind !== 'offer-request' && s.kind !== 'leave' && s.kind !== 'offer' && s.kind !== 'answer' && s.kind !== 'ice') {
    return null;
  }
  if (typeof s.from !== 'string' || s.from.length === 0 || s.from.length > 64) return null;
  if (s.to !== undefined && (typeof s.to !== 'string' || s.to.length > 64)) return null;
  return {
    kind: s.kind,
    from: s.from,
    to: s.to,
    sdp: typeof s.sdp === 'string' ? s.sdp : undefined,
    candidate: s.candidate && typeof s.candidate === 'object' ? s.candidate : undefined,
  };
}

/** Token-bucket per-sender rate limiter: allows a short ICE candidate burst (60) while averaging 20/s. */
export class SignalRateLimiter {
  private readonly buckets = new Map<string, { tokens: number; lastMs: number }>();

  constructor(
    private readonly refillPerSecond = PARTY_VOICE_SIGNALS_PER_SEC,
    private readonly burst = PARTY_VOICE_SIGNAL_BURST,
  ) {}

  allow(sender: string, nowMs = Date.now()): boolean {
    const state = this.buckets.get(sender) ?? { tokens: this.burst, lastMs: nowMs };
    const elapsedSec = Math.max(0, (nowMs - state.lastMs) / 1000);
    state.tokens = Math.min(this.burst, state.tokens + elapsedSec * this.refillPerSecond);
    state.lastMs = nowMs;
    if (state.tokens < 1) {
      this.buckets.set(sender, state);
      return false;
    }
    state.tokens -= 1;
    this.buckets.set(sender, state);
    return true;
  }

  forget(sender: string): void {
    this.buckets.delete(sender);
  }

  clear(): void {
    this.buckets.clear();
  }
}

export interface PartyVoiceOptions {
  selfName: string;
  hostConfig: () => PartyVoiceHostConfig;
  sendSignal: (signal: PartyVoiceSignal) => void;
  onChange?: () => void;
  location?: Pick<Location, 'protocol' | 'hostname'>;
  getUserMedia?: (constraints: MediaStreamConstraints) => Promise<MediaStream>;
  createPeerConnection?: (config: RTCConfiguration) => RTCPeerConnection;
  createAudioElement?: () => HTMLAudioElement;
}

interface PeerEntry {
  name: string;
  pc: RTCPeerConnection;
  audio: HTMLAudioElement | null;
  state: PeerLinkState;
  muted: boolean;
  volume: number;
  restarted: boolean;
  iceTimer: ReturnType<typeof setTimeout> | null;
}

/**
 * Per-session peer-to-peer WebRTC party voice manager.
 * Starts completely inactive until `join()` is explicitly called after IP disclosure.
 */
export class PartyVoiceManager {
  private readonly peers = new Map<string, PeerEntry>();
  private readonly memberPrefs = new Map<string, { muted: boolean; volume: number }>();
  private readonly rateLimiter = new SignalRateLimiter();
  private localStream: MediaStream | null = null;
  private joined = false;
  private selfMuted = false;
  private deafened = false;
  private pttHeld = false;
  private pttCode = PARTY_VOICE_DEFAULT_PTT_CODE;
  private activeParty = new Set<string>();

  constructor(private readonly options: PartyVoiceOptions) {}

  get isJoined(): boolean {
    return this.joined;
  }

  get isHostEnabled(): boolean {
    return Boolean(this.options.hostConfig().enabled);
  }

  get isHttpsReady(): boolean {
    return isSecureOriginForMic(this.options.location);
  }

  get isTransmitting(): boolean {
    return this.joined && !this.selfMuted && !this.deafened && this.pttHeld;
  }

  get isSelfMuted(): boolean {
    return this.selfMuted;
  }

  get isDeafened(): boolean {
    return this.deafened;
  }

  get pushToTalkCode(): string {
    return this.pttCode;
  }

  setPushToTalkCode(code: string): void {
    if (code && code.length > 0) this.pttCode = code;
  }

  getPeerStatuses(): PartyVoicePeerStatus[] {
    return [...this.peers.values()].map((p) => ({
      name: p.name,
      state: p.state,
      muted: p.muted,
      volume: p.volume,
    }));
  }

  /** Ends an active call immediately if the host turned voice chat off. */
  syncHostConfig(): void {
    if (this.joined && !this.isHostEnabled) {
      this.leave();
    } else {
      this.options.onChange?.();
    }
  }

  /** Synchronizes active party membership; drops peers that left and leaves voice if hero left the party. */
  setPartyMembers(names: readonly string[]): void {
    this.activeParty = new Set(names.filter((n) => n !== this.options.selfName));
    if (this.joined && this.activeParty.size === 0) {
      this.leave();
      return;
    }
    for (const name of [...this.peers.keys()]) {
      if (!this.activeParty.has(name)) {
        this.closePeer(name);
      }
    }
    this.options.onChange?.();
  }

  /** Joins party voice for THIS session only (never auto-called on reload). */
  async join(ipDisclosureAccepted: boolean): Promise<{ ok: boolean; reason?: 'disabled' | 'insecure' | 'consent' | 'mic-denied' }> {
    if (!this.isHostEnabled) return { ok: false, reason: 'disabled' };
    if (!this.isHttpsReady) return { ok: false, reason: 'insecure' };
    if (!ipDisclosureAccepted) return { ok: false, reason: 'consent' };
    if (this.joined) return { ok: true };

    const getMedia = this.options.getUserMedia
      ?? ((constraints: MediaStreamConstraints) => navigator.mediaDevices.getUserMedia(constraints));
    try {
      this.localStream = await getMedia({
        audio: { echoCancellation: true, noiseSuppression: true, channelCount: 1 },
        video: false,
      });
    } catch {
      return { ok: false, reason: 'mic-denied' };
    }

    this.joined = true;
    this.pttHeld = false;
    this.applyLocalTrackEnabled();
    this.options.sendSignal({ kind: 'join', from: this.options.selfName });
    this.options.onChange?.();
    return { ok: true };
  }

  /** Leaves voice chat, stops mic tracks, and closes all peer connections immediately. */
  leave(): void {
    if (this.joined) {
      this.options.sendSignal({ kind: 'leave', from: this.options.selfName });
    }
    this.joined = false;
    this.pttHeld = false;
    this.rateLimiter.clear();
    for (const name of [...this.peers.keys()]) {
      this.closePeer(name);
    }
    if (this.localStream) {
      for (const track of this.localStream.getTracks()) {
        track.stop();
      }
      this.localStream = null;
    }
    this.options.onChange?.();
  }

  setPttHeld(held: boolean): void {
    if (this.pttHeld === held) return;
    this.pttHeld = held;
    this.applyLocalTrackEnabled();
    this.options.onChange?.();
  }

  setSelfMuted(muted: boolean): void {
    this.selfMuted = muted;
    this.applyLocalTrackEnabled();
    this.options.onChange?.();
  }

  setDeafened(deafened: boolean): void {
    this.deafened = deafened;
    if (deafened) this.selfMuted = true;
    this.applyLocalTrackEnabled();
    for (const peer of this.peers.values()) {
      this.applyPeerAudio(peer);
    }
    this.options.onChange?.();
  }

  setMemberMuted(name: string, muted: boolean): void {
    const pref = this.memberPrefs.get(name) ?? { muted: false, volume: 1 };
    pref.muted = muted;
    this.memberPrefs.set(name, pref);
    const peer = this.peers.get(name);
    if (peer) {
      peer.muted = muted;
      this.applyPeerAudio(peer);
    }
    this.options.onChange?.();
  }

  setMemberVolume(name: string, volume: number): void {
    const clamped = clampVoiceVolume(volume);
    const pref = this.memberPrefs.get(name) ?? { muted: false, volume: 1 };
    pref.volume = clamped;
    this.memberPrefs.set(name, pref);
    const peer = this.peers.get(name);
    if (peer) {
      peer.volume = clamped;
      this.applyPeerAudio(peer);
    }
    this.options.onChange?.();
  }

  async handleSignal(raw: unknown): Promise<void> {
    if (!this.joined) return;
    if (!this.isHostEnabled) {
      this.leave();
      return;
    }
    const signal = validateSignal(raw);
    if (!signal || signal.from === this.options.selfName) return;
    if (signal.to && signal.to !== this.options.selfName) return;
    // Strict allowlist: with an empty party, refuse every signal so strangers cannot trigger an answer/IP leak.
    if (!this.activeParty.has(signal.from)) return;
    if (!this.rateLimiter.allow(signal.from)) return;

    if (signal.kind === 'leave') {
      this.closePeer(signal.from);
      this.rateLimiter.forget(signal.from);
      this.options.onChange?.();
      return;
    }

    if (signal.kind === 'join' || signal.kind === 'offer-request') {
      if (this.peers.size >= PARTY_VOICE_MAX_PEERS && !this.peers.has(signal.from)) return;
      // Deterministic glare tie-breaker: only the lexicographically smaller name sends the offer.
      const shouldOffer = this.options.selfName.localeCompare(signal.from) < 0;
      if (!shouldOffer) {
        if (signal.kind === 'join') {
          this.options.sendSignal({ kind: 'offer-request', from: this.options.selfName, to: signal.from });
        }
        return;
      }
      if (this.peers.has(signal.from) && signal.kind === 'offer-request') return;
      const entry = this.getOrCreatePeer(signal.from);
      const offer = await entry.pc.createOffer();
      await entry.pc.setLocalDescription(offer);
      this.options.sendSignal({ kind: 'offer', from: this.options.selfName, to: signal.from, sdp: offer.sdp });
      return;
    }

    if (signal.kind === 'offer' && signal.sdp) {
      if (this.peers.size >= PARTY_VOICE_MAX_PEERS && !this.peers.has(signal.from)) return;
      const entry = this.getOrCreatePeer(signal.from);
      await entry.pc.setRemoteDescription({ type: 'offer', sdp: signal.sdp });
      const answer = await entry.pc.createAnswer();
      await entry.pc.setLocalDescription(answer);
      this.options.sendSignal({ kind: 'answer', from: this.options.selfName, to: signal.from, sdp: answer.sdp });
      return;
    }

    if (signal.kind === 'answer' && signal.sdp) {
      const entry = this.peers.get(signal.from);
      if (!entry) return;
      await entry.pc.setRemoteDescription({ type: 'answer', sdp: signal.sdp });
      return;
    }

    if (signal.kind === 'ice' && signal.candidate) {
      const entry = this.peers.get(signal.from);
      if (!entry) return;
      await entry.pc.addIceCandidate(signal.candidate);
    }
  }

  private applyLocalTrackEnabled(): void {
    const active = this.isTransmitting;
    if (!this.localStream) return;
    for (const track of this.localStream.getAudioTracks()) {
      track.enabled = active;
    }
  }

  private applyPeerAudio(peer: PeerEntry): void {
    if (!peer.audio) return;
    peer.audio.muted = this.deafened || peer.muted;
    peer.audio.volume = clampVoiceVolume(peer.volume);
  }

  private getOrCreatePeer(name: string): PeerEntry {
    const existing = this.peers.get(name);
    if (existing) return existing;

    const stun = sanitizeStunUrls(this.options.hostConfig().stunUrls);
    const rtcConfig: RTCConfiguration = {
      iceServers: stun.length > 0 ? [{ urls: stun }] : [],
    };
    const pc = this.options.createPeerConnection
      ? this.options.createPeerConnection(rtcConfig)
      : new RTCPeerConnection(rtcConfig);

    const pref = this.memberPrefs.get(name) ?? { muted: false, volume: 1 };
    const entry: PeerEntry = {
      name,
      pc,
      audio: null,
      state: 'connecting',
      muted: pref.muted,
      volume: pref.volume,
      restarted: false,
      iceTimer: null,
    };

    if (this.localStream) {
      for (const track of this.localStream.getAudioTracks()) {
        pc.addTrack(track, this.localStream);
      }
    }

    pc.onicecandidate = (event) => {
      if (event.candidate) {
        this.options.sendSignal({
          kind: 'ice',
          from: this.options.selfName,
          to: name,
          candidate: event.candidate.toJSON ? event.candidate.toJSON() : event.candidate,
        });
      }
    };

    pc.ontrack = (event) => {
      const stream = event.streams[0];
      if (!stream) return;
      if (!entry.audio && (this.options.createAudioElement || typeof document !== 'undefined')) {
        entry.audio = this.options.createAudioElement
          ? this.options.createAudioElement()
          : document.createElement('audio');
        entry.audio.autoplay = true;
      }
      if (entry.audio) {
        entry.audio.srcObject = stream;
        this.applyPeerAudio(entry);
      }
    };

    pc.oniceconnectionstatechange = () => {
      const s = pc.iceConnectionState;
      if (s === 'connected' || s === 'completed') {
        entry.state = 'connected';
        if (entry.iceTimer) { clearTimeout(entry.iceTimer); entry.iceTimer = null; }
        this.options.onChange?.();
      } else if (s === 'failed') {
        if (!entry.restarted && typeof pc.restartIce === 'function') {
          entry.restarted = true;
          pc.restartIce();
        } else {
          entry.state = 'failed';
          this.options.onChange?.();
        }
      } else if (s === 'closed') {
        entry.state = 'closed';
        this.options.onChange?.();
      }
    };

    entry.iceTimer = setTimeout(() => {
      if (entry.state === 'connecting') {
        entry.state = 'failed';
        this.options.onChange?.();
      }
    }, PARTY_VOICE_ICE_TIMEOUT_MS);

    this.peers.set(name, entry);
    this.options.onChange?.();
    return entry;
  }

  private closePeer(name: string): void {
    const entry = this.peers.get(name);
    if (!entry) return;
    if (entry.iceTimer) {
      clearTimeout(entry.iceTimer);
      entry.iceTimer = null;
    }
    entry.state = 'closed';
    try { entry.pc.close(); } catch { /* ignore */ }
    if (entry.audio) {
      entry.audio.srcObject = null;
      entry.audio = null;
    }
    this.peers.delete(name);
  }
}
