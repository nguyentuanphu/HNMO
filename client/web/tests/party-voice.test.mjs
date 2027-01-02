import test from 'node:test';
import assert from 'node:assert/strict';
import {
  DEFAULT_PARTY_VOICE_HOST_CONFIG,
  PARTY_VOICE_DEFAULT_PTT_CODE,
  PARTY_VOICE_MAX_SIGNAL_BYTES,
  PartyVoiceManager,
  SignalRateLimiter,
  clampVoiceVolume,
  isSecureOriginForMic,
  sanitizeStunUrls,
  validateSignal,
} from '../public/js/game/partyVoice.js';

function fakeTrack() {
  return { enabled: true, stopped: false, stop() { this.stopped = true; } };
}

function fakeStream(track) {
  return { getTracks: () => [track], getAudioTracks: () => [track] };
}

function fakePeerConnection() {
  return {
    iceConnectionState: 'new',
    onicecandidate: null,
    ontrack: null,
    oniceconnectionstatechange: null,
    closed: false,
    restarted: false,
    addTrack() {},
    async createOffer() { return { type: 'offer', sdp: 'v=0 offer' }; },
    async createAnswer() { return { type: 'answer', sdp: 'v=0 answer' }; },
    async setLocalDescription() {},
    async setRemoteDescription() {},
    async addIceCandidate() {},
    restartIce() { this.restarted = true; },
    close() { this.closed = true; this.iceConnectionState = 'closed'; },
  };
}

test('defaults are OFF, PTT is Backquote (B is reserved), volume clamped 0..100 %, no TURN', () => {
  assert.equal(DEFAULT_PARTY_VOICE_HOST_CONFIG.enabled, false);
  assert.deepEqual(DEFAULT_PARTY_VOICE_HOST_CONFIG.stunUrls, []);
  assert.equal(PARTY_VOICE_DEFAULT_PTT_CODE, 'Backquote');
  assert.equal(clampVoiceVolume(2.0), 1);
  assert.equal(clampVoiceVolume(-0.5), 0);
  assert.equal(clampVoiceVolume(0.45), 0.45);
  assert.deepEqual(
    sanitizeStunUrls(['stun:stun.l.google.com:19302', 'turn:paid.example.com:3478', 'turns:paid.example.com:5349', 'http://bad']),
    ['stun:stun.l.google.com:19302'],
  );
});

test('HTTPS check rejects plain http origins and allows https and localhost', () => {
  assert.equal(isSecureOriginForMic({ protocol: 'http:', hostname: 'play.example.com' }), false);
  assert.equal(isSecureOriginForMic({ protocol: 'https:', hostname: 'play.example.com' }), true);
  assert.equal(isSecureOriginForMic({ protocol: 'http:', hostname: '127.0.0.1' }), true);
  assert.equal(isSecureOriginForMic({ protocol: 'http:', hostname: 'localhost' }), true);
});

test('signal validation enforces size limit and rate limit', () => {
  assert.equal(validateSignal({ kind: 'join', from: 'Alice' })?.kind, 'join');
  assert.equal(validateSignal({ kind: 'offer', from: 'Alice', sdp: 'x'.repeat(PARTY_VOICE_MAX_SIGNAL_BYTES + 1) }), null);
  const limiter = new SignalRateLimiter(20, 3);
  assert.equal(limiter.allow('Alice', 1000), true);
  assert.equal(limiter.allow('Alice', 1000), true);
  assert.equal(limiter.allow('Alice', 1000), true);
  assert.equal(limiter.allow('Alice', 1000), false);
  // After 50ms at 20/s, 1 token refills.
  assert.equal(limiter.allow('Alice', 1050), true);
});

test('join requires host switch, HTTPS, and explicit IP disclosure consent; PTT/mute/leave work cleanly', async () => {
  const track = fakeTrack();
  const sent = [];
  const audio = { autoplay: false, srcObject: null, muted: false, volume: 1 };
  let hostEnabled = false;

  const voice = new PartyVoiceManager({
    selfName: 'Alice',
    hostConfig: () => ({ enabled: hostEnabled, stunUrls: [] }),
    sendSignal: (s) => sent.push(s),
    location: { protocol: 'https:', hostname: 'play.example.com' },
    getUserMedia: async () => fakeStream(track),
    createPeerConnection: fakePeerConnection,
    createAudioElement: () => audio,
  });

  // Off by default when host switch is false
  assert.equal((await voice.join(true)).reason, 'disabled');
  hostEnabled = true;

  // Requires explicit IP disclosure consent before asking for mic
  assert.equal((await voice.join(false)).reason, 'consent');

  // Join succeeds with track disabled until PTT is held
  assert.equal((await voice.join(true)).ok, true);
  assert.equal(track.enabled, false);

  voice.setPttHeld(true);
  assert.equal(track.enabled, true);
  voice.setSelfMuted(true);
  assert.equal(track.enabled, false);
  voice.setSelfMuted(false);
  assert.equal(track.enabled, true);
  voice.setPttHeld(false);
  assert.equal(track.enabled, false);

  // Pair signaling: stranger is refused when activeParty is empty; Bob works once in party
  await voice.handleSignal({ kind: 'join', from: 'Stranger' });
  assert.equal(sent.some((s) => s.to === 'Stranger'), false);

  voice.setPartyMembers(['Alice', 'Bob']);
  await voice.handleSignal({ kind: 'join', from: 'Bob' });
  assert.equal(sent.some((s) => s.kind === 'offer' && s.to === 'Bob'), true);
  voice.setMemberVolume('Bob', 1.8);
  assert.equal(voice.getPeerStatuses()[0].volume, 1);
  voice.setMemberMuted('Bob', true);
  assert.equal(voice.getPeerStatuses()[0].muted, true);

  // Leaving party leaves voice completely and stops mic track
  voice.setPartyMembers(['Alice']);
  assert.equal(voice.getPeerStatuses().length, 0);
  assert.equal(voice.isJoined, false);
  assert.equal(track.stopped, true);

  // Host disabling voice mid-call terminates active call
  const track2 = fakeTrack();
  const voice2 = new PartyVoiceManager({
    selfName: 'Alice',
    hostConfig: () => ({ enabled: hostEnabled, stunUrls: [] }),
    sendSignal: () => {},
    location: { protocol: 'https:', hostname: 'play.example.com' },
    getUserMedia: async () => fakeStream(track2),
    createPeerConnection: fakePeerConnection,
    createAudioElement: () => audio,
  });
  assert.equal((await voice2.join(true)).ok, true);
  hostEnabled = false;
  voice2.syncHostConfig();
  assert.equal(voice2.isJoined, false);
  assert.equal(track2.stopped, true);
});

test('PartyVoicePanel hides the Voice jump button when host turns voice off and restores it when turned back on', async () => {
  const fs = await import('node:fs');
  const path = await import('node:path');
  const { fileURLToPath } = await import('node:url');
  const dir = path.dirname(fileURLToPath(import.meta.url));
  const src = fs.readFileSync(path.join(dir, '../src/ui/partyVoicePanel.ts'), 'utf8');
  assert.match(src, /this\.jumpBtn\.hidden\s*=\s*!this\.voice\.isHostEnabled;/);
  assert.match(src, /\.hnmo-pv-jump\[hidden\]\s*\{\s*display:\s*none\s*!important;\s*\}/);
});
