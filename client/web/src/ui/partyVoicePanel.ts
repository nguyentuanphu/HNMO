// UI bar for Item 35 (Party Voice Chat) mounted inside the Party window (#panel).
// Built from the game's own frame and button artwork (gameArt.ts: tiled-box + 9-patch buttons),
// with Season 9 overrides via seasonNineLook.ts when in a Season 9 realm.
// Strictly opt-in per session:
//   - Host switch OFF: displays plain EN/VI notice (no dead Join button).
//   - Plain http:// (non-localhost): displays HTTPS required notice (no dead Join button).
//   - Before joining: displays plain IP disclosure line + explicit "Join party voice" button.
//   - When joined: Backquote (`) PTT hint + touch hold-to-talk button, Mute mic, Deafen,
//     and per-member mute / 0..100 % volume / "No direct link" amber state.

import { currentLanguage } from '../i18n.js';
import { isImeComposing, isTyping } from '../game/windowKeys.js';
import { PARTY_VOICE_TEXT, type PartyVoiceManager } from '../game/partyVoice.js';
import { gameArtStyle, gameButtonLook } from './gameArt.js';
import { isTouchViewport } from './rml.js';
import { syncSeasonNineLook } from './seasonNineLook.js';

const PANEL_LAYOUT_CSS = `
.hnmo-pv-box {
  position: relative;
  margin: 4px 2px 6px;
  padding: 5px 6px;
  font-size: 10px;
  line-height: 1.3;
  color: #e6dfd2;
  background: transparent;
}
.hnmo-pv-note {
  color: #d6c8ad;
  margin-bottom: 4px;
}
.hnmo-pv-warn {
  color: #f0b86c;
  margin-bottom: 4px;
}
.hnmo-pv-row {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  align-items: center;
  margin-top: 3px;
}
.hnmo-pv-btn {
  padding: 0 12px !important;
  height: 24px !important;
  line-height: 24px !important;
  font-size: 10px !important;
  color: #f3e8d2;
  box-sizing: border-box;
  white-space: nowrap;
}
.hnmo-pv-jump {
  position: absolute;
  left: 50%;
  bottom: 4px;
  transform: translateX(-50%);
  z-index: 6;
  padding: 0 14px !important;
  height: 18px !important;
  line-height: 18px !important;
  font-size: 9.5px !important;
  color: #f3e8d2;
  box-sizing: border-box;
  white-space: nowrap;
  cursor: pointer;
}
.hnmo-pv-jump[hidden] {
  display: none !important;
}
.hnmo-pv-jump.active {
  color: #9ef0a6;
  font-weight: bold;
}
.hnmo-pv-btn.active {
  color: #9ef0a6;
  font-weight: bold;
}
.hnmo-pv-btn.muted {
  color: #f09090;
}
.hnmo-pv-peer {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-top: 3px;
  font-size: 9.5px;
}
.hnmo-pv-peer-name {
  flex: 1 1 auto;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.hnmo-pv-peer-name.failed {
  color: #f0b86c;
}
.hnmo-pv-vol {
  width: 48px;
}
`;

const PANEL_ART_RCSS = `
.hnmo-pv-box {
  decorator: tiled-box(hnmo-frame-tl, hnmo-frame-t, hnmo-frame-tr, hnmo-frame-l, hnmo-frame-c, hnmo-frame-r, hnmo-frame-bl, hnmo-frame-b, hnmo-frame-br);
}
${gameButtonLook('.hnmo-pv-btn')}
${gameButtonLook('.hnmo-pv-jump')}
`;

export class PartyVoicePanel {
  private readonly root: HTMLDivElement;
  private readonly jumpBtn: HTMLButtonElement;
  private readonly layoutStyleEl: HTMLStyleElement;
  private readonly artStyleEl: HTMLStyleElement;
  private readonly onKeyDown: (event: KeyboardEvent) => void;
  private readonly onKeyUp: (event: KeyboardEvent) => void;
  private readonly onBlur: () => void;
  private readonly onVisibilityChange: () => void;
  private lastError: string | null = null;

  constructor(private readonly voice: PartyVoiceManager) {
    this.layoutStyleEl = document.createElement('style');
    this.layoutStyleEl.textContent = PANEL_LAYOUT_CSS;
    this.artStyleEl = gameArtStyle(PANEL_ART_RCSS);
    this.root = document.createElement('div');
    this.root.className = 'hnmo-pv-box hnmo-frame';
    this.root.addEventListener('pointerdown', (e) => e.stopPropagation());
    this.jumpBtn = document.createElement('button');
    this.jumpBtn.type = 'button';
    this.jumpBtn.className = 'hnmo-pv-jump hnmo-btn';
    this.jumpBtn.dataset.pvAction = 'jump';
    this.jumpBtn.addEventListener('pointerdown', (e) => e.stopPropagation());
    this.jumpBtn.addEventListener('click', () => {
      const list = this.root.parentElement;
      if (list && list.scrollHeight > list.clientHeight) {
        list.scrollTo({ top: list.scrollHeight, behavior: 'smooth' });
      }
      this.root.scrollIntoView({ block: 'end', behavior: 'smooth' });
    });

    this.onKeyDown = (event) => {
      if (!this.voice.isJoined || event.repeat || isImeComposing(event) || isTyping(event)) return;
      if (event.code === this.voice.pushToTalkCode) {
        this.voice.setPttHeld(true);
      }
    };
    this.onKeyUp = (event) => {
      if (!this.voice.isJoined) return;
      if (event.code === this.voice.pushToTalkCode) {
        this.voice.setPttHeld(false);
      }
    };
    this.onBlur = () => {
      if (this.voice.isJoined) this.voice.setPttHeld(false);
    };
    this.onVisibilityChange = () => {
      if (document.hidden && this.voice.isJoined) this.voice.setPttHeld(false);
    };
  }

  mount(panel: HTMLElement, listContainer?: HTMLElement): void {
    const owner = panel.getRootNode() as ShadowRoot | Document;
    if (!this.layoutStyleEl.isConnected) owner.appendChild(this.layoutStyleEl);
    if (!this.artStyleEl.isConnected) owner.appendChild(this.artStyleEl);
    syncSeasonNineLook(this.root);
    syncSeasonNineLook(this.jumpBtn);
    const target = listContainer ?? panel;
    if (!this.root.isConnected) target.appendChild(this.root);
    if (!this.jumpBtn.isConnected) panel.appendChild(this.jumpBtn);
    window.addEventListener('keydown', this.onKeyDown);
    window.addEventListener('keyup', this.onKeyUp);
    window.addEventListener('blur', this.onBlur);
    document.addEventListener('visibilitychange', this.onVisibilityChange);
    this.render();
  }

  unmount(): void {
    window.removeEventListener('keydown', this.onKeyDown);
    window.removeEventListener('keyup', this.onKeyUp);
    window.removeEventListener('blur', this.onBlur);
    document.removeEventListener('visibilitychange', this.onVisibilityChange);
    this.layoutStyleEl.remove();
    this.artStyleEl.remove();
    this.jumpBtn.remove();
    this.root.remove();
  }

  render(): void {
    const vi = currentLanguage() === 'vi';
    const tx = (pair: { en: string; vi: string }) => (vi ? pair.vi : pair.en);
    this.jumpBtn.hidden = !this.voice.isHostEnabled;
    this.jumpBtn.textContent = this.voice.isJoined
      ? (vi ? 'Thoại ●' : 'Voice ●')
      : (vi ? 'Thoại' : 'Voice');
    this.jumpBtn.title = this.voice.isHostEnabled
      ? (vi ? 'Mở mục voice chat party' : 'Open party voice section')
      : tx(PARTY_VOICE_TEXT.hostDisabled);
    this.jumpBtn.classList.toggle('active', this.voice.isJoined);
    this.root.innerHTML = '';

    if (!this.voice.isHostEnabled) {
      const note = document.createElement('div');
      note.className = 'hnmo-pv-note';
      note.textContent = tx(PARTY_VOICE_TEXT.hostDisabled);
      this.root.appendChild(note);
      return;
    }

    if (!this.voice.isHttpsReady) {
      const warn = document.createElement('div');
      warn.className = 'hnmo-pv-warn';
      warn.textContent = tx(PARTY_VOICE_TEXT.httpsRequired);
      this.root.appendChild(warn);
      return;
    }

    if (!this.voice.isJoined) {
      const ip = document.createElement('div');
      ip.className = 'hnmo-pv-warn';
      ip.textContent = tx(PARTY_VOICE_TEXT.ipDisclosure);
      this.root.appendChild(ip);

      if (this.lastError) {
        const err = document.createElement('div');
        err.className = 'hnmo-pv-warn';
        err.textContent = this.lastError;
        this.root.appendChild(err);
      }

      const joinBtn = document.createElement('button');
      joinBtn.type = 'button';
      joinBtn.className = 'hnmo-pv-btn hnmo-btn';
      joinBtn.dataset.pvAction = 'join';
      joinBtn.textContent = tx(PARTY_VOICE_TEXT.joinLabel);
      joinBtn.addEventListener('click', async () => {
        this.lastError = null;
        const result = await this.voice.join(true);
        if (!result.ok) {
          this.lastError = result.reason === 'mic-denied'
            ? (vi ? 'Không được cấp quyền micrô.' : 'Microphone permission denied.')
            : tx(PARTY_VOICE_TEXT.hostDisabled);
        }
        this.render();
      });
      this.root.appendChild(joinBtn);
      return;
    }

    if (!isTouchViewport()) {
      const hint = document.createElement('div');
      hint.className = 'hnmo-pv-note';
      hint.textContent = tx(PARTY_VOICE_TEXT.pttHint);
      this.root.appendChild(hint);
    }

    const row = document.createElement('div');
    row.className = 'hnmo-pv-row';

    const pttBtn = document.createElement('button');
    pttBtn.type = 'button';
    pttBtn.className = `hnmo-pv-btn hnmo-btn${this.voice.isTransmitting ? ' active' : ''}`;
    pttBtn.textContent = tx(PARTY_VOICE_TEXT.holdToTalk);
    pttBtn.addEventListener('pointerdown', (e) => { e.stopPropagation(); this.voice.setPttHeld(true); });
    const release = () => this.voice.setPttHeld(false);
    pttBtn.addEventListener('pointerup', release);
    pttBtn.addEventListener('pointerleave', release);
    pttBtn.addEventListener('pointercancel', release);

    const muteBtn = document.createElement('button');
    muteBtn.type = 'button';
    muteBtn.className = `hnmo-pv-btn hnmo-btn${this.voice.isSelfMuted ? ' muted' : ''}`;
    muteBtn.textContent = tx(this.voice.isSelfMuted ? PARTY_VOICE_TEXT.unmuteSelf : PARTY_VOICE_TEXT.muteSelf);
    muteBtn.addEventListener('click', () => this.voice.setSelfMuted(!this.voice.isSelfMuted));

    const deafBtn = document.createElement('button');
    deafBtn.type = 'button';
    deafBtn.className = `hnmo-pv-btn hnmo-btn${this.voice.isDeafened ? ' muted' : ''}`;
    deafBtn.textContent = tx(this.voice.isDeafened ? PARTY_VOICE_TEXT.undeafen : PARTY_VOICE_TEXT.deafen);
    deafBtn.addEventListener('click', () => this.voice.setDeafened(!this.voice.isDeafened));

    const leaveBtn = document.createElement('button');
    leaveBtn.type = 'button';
    leaveBtn.className = 'hnmo-pv-btn hnmo-btn';
    leaveBtn.textContent = tx(PARTY_VOICE_TEXT.leaveLabel);
    leaveBtn.addEventListener('click', () => this.voice.leave());

    row.append(pttBtn, muteBtn, deafBtn, leaveBtn);
    this.root.appendChild(row);

    for (const peer of this.voice.getPeerStatuses()) {
      const pRow = document.createElement('div');
      pRow.className = 'hnmo-pv-peer';

      const name = document.createElement('span');
      name.className = `hnmo-pv-peer-name${peer.state === 'failed' ? ' failed' : ''}`;
      name.textContent = peer.state === 'failed'
        ? `${peer.name} · ${tx(PARTY_VOICE_TEXT.noDirectLink)}`
        : peer.name;

      const pMute = document.createElement('button');
      pMute.type = 'button';
      pMute.className = `hnmo-pv-btn hnmo-btn${peer.muted ? ' muted' : ''}`;
      pMute.textContent = peer.muted ? '🔇' : '🔊';
      pMute.addEventListener('click', () => this.voice.setMemberMuted(peer.name, !peer.muted));

      const vol = document.createElement('input');
      vol.type = 'range';
      vol.className = 'hnmo-pv-vol';
      vol.min = '0';
      vol.max = '100';
      vol.value = String(Math.round(peer.volume * 100));
      vol.setAttribute('aria-label', `${peer.name} volume`);
      vol.addEventListener('input', () => this.voice.setMemberVolume(peer.name, Number(vol.value) / 100));

      pRow.append(name, pMute, vol);
      this.root.appendChild(pRow);
    }
  }
}
