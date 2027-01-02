// The page of the live view's frame (live-watch.html): the stream's connection, the picture, a line of text and two
// buttons. It starts only inside the account page (ui/liveWatch.ts), and loads the game's files only after the server
// let it watch.

import * as THREE from 'three';
import { currentLanguage, savedLanguage, setLanguage } from '../i18n.js';
import { mapName } from '../world.js';
import { loadImage } from '../ui/rml.js';
import { loadThemeFonts } from '../ui/nativeText.js';
import { buildLivePortalUrl } from '../ui/liveCharacterView.js';
import type { LiveWatchFrame, LiveWatchOptions } from '../ui/liveWatch.js';
import { createWebGLRenderer, webglUnavailableText } from '../webglGuard.js';
import { LiveWatchView, WATCH_QUALITY } from './liveWatchView.js';
import { buildEventSpectateUrl, SpectatorLink, type HelloMessage, type SpectatorEvents } from './spectatorLink.js';

/** Out of sight this long, the stream is closed; a short look at another tab doesn't cost a new start. */
const CLOSE_AFTER_HIDDEN_MS = 10_000;
const EVENT_PING_INTERVAL_MS = 25_000;

const TEXTS = {
  live: { en: 'Live · watch only', vi: 'Trực tiếp · chỉ xem' },
  connecting: { en: 'Connecting...', vi: 'Đang kết nối...' },
  fullscreen: { en: 'Full screen', vi: 'Toàn màn hình' },
  leaveFullscreen: { en: 'Exit full screen', vi: 'Thu nhỏ' },
  soundOn: { en: 'Turn sound on', vi: 'Bật tiếng' },
  soundOff: { en: 'Turn sound off', vi: 'Tắt tiếng' },
  turn: { en: 'Turn the phone sideways for a wider picture', vi: 'Xoay ngang điện thoại để xem rộng hơn' },
  watchers: { en: 'watching', vi: 'người xem' },
  pvpDelay: { en: 'Delayed ~{s}s', vi: 'Trễ ~{s}s' },
  startsIn: { en: 'Starts in {s} seconds', vi: 'Bắt đầu sau {s} giây' },
  waitingPicture: { en: 'Waiting for the first picture...', vi: 'Đang chờ hình ảnh đầu tiên...' },
  hpHidden: { en: 'HP hidden', vi: 'ẩn HP' },
} as const;
const tx = (key: keyof typeof TEXTS): string => TEXTS[key][currentLanguage() === 'vi' ? 'vi' : 'en'];

const byId = <T extends HTMLElement>(id: string): T => document.getElementById(id) as T;

class LiveWatchPage {
  private readonly line = byId('liveLine');
  private readonly notice = byId('liveNotice');
  private readonly fullscreen = byId<HTMLButtonElement>('liveFullscreen');
  private readonly sound = byId<HTMLButtonElement>('liveSound');
  private link: SpectatorLink | null = null;
  private hello: HelloMessage | null = null;
  private soundOn = false;
  private loading: { map: number; progress: number } | null = null;
  private inView = true;
  private closeTimer: ReturnType<typeof setTimeout> | undefined;
  private pingTimer: ReturnType<typeof setInterval> | undefined;
  private delayTimer: ReturnType<typeof setInterval> | undefined;
  private waitingDelayRemaining = 0;
  private waitingForFirstPicture = false;
  private viewerCount: number | undefined;

  constructor(private readonly options: LiveWatchOptions, readonly view: LiveWatchView) {
    view.sounds.audio.setSoundOnPage(false);
    this.sound.addEventListener('click', () => {
      this.soundOn = !this.soundOn;
      view.sounds.audio.setSoundOnPage(this.soundOn);
      this.showTexts();
    });
    this.fullscreen.hidden = !document.fullscreenEnabled;
    this.fullscreen.addEventListener('click', () => { void this.toggleFullscreen().catch(() => undefined); });
    window.matchMedia('(orientation: portrait)').addEventListener('change', () => this.showTexts());
    window.addEventListener('resize', () => this.showTexts());
    document.addEventListener('fullscreenchange', () => this.showTexts());
    new ResizeObserver(() => view.resize()).observe(byId('view'));
    document.addEventListener('visibilitychange', () => this.sightChanged());
    new IntersectionObserver((entries) => {
      this.inView = entries[entries.length - 1].isIntersecting;
      this.sightChanged();
    }).observe(byId('view'));
    // The account page's language: it saves the choice, which this page hears as a storage event.
    window.addEventListener('storage', () => { void this.followLanguage(); });
    this.showTexts();
    if (this.seen) this.connect();
  }

  progress(map: number, progress: number): void {
    this.loading = { map, progress };
    this.showTexts();
  }

  shown(): void {
    this.loading = null;
    this.waitingForFirstPicture = false;
    this.showTexts();
    if (this.seen) this.view.start();
  }

  /** Full screen lies sideways on a phone where the browser can turn it; elsewhere a line asks for that. */
  private async toggleFullscreen(): Promise<void> {
    if (document.fullscreenElement) { await document.exitFullscreen(); return; }
    await document.documentElement.requestFullscreen();
    const orientation = screen.orientation as ScreenOrientation & { lock?(to: string): Promise<void> };
    await orientation.lock?.('landscape');
  }

  private get seen(): boolean { return this.inView && document.visibilityState !== 'hidden'; }

  private sightChanged(): void {
    clearTimeout(this.closeTimer);
    if (this.seen) {
      if (!this.link) this.connect();
      else if (!this.loading && this.hello) this.view.start();
      return;
    }
    this.view.stop();
    this.closeTimer = setTimeout(() => this.disconnect(), CLOSE_AFTER_HIDDEN_MS);
  }

  private connect(): void {
    const { realm, character, mode, roomId } = this.options;
    const isEvent = mode === 'event' && Boolean(roomId);
    let wsUrl: string;
    if (isEvent) {
      wsUrl = buildEventSpectateUrl(realm, roomId!, location.href);
    } else {
      const url = new URL(buildLivePortalUrl('stream', { season: realm, characterName: character }).replace('/live/stream', '/live/spectate'), location.href);
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      wsUrl = url.toString();
    }
    const events: SpectatorEvents = {
      onHello: async (hello) => {
        this.hello = hello;
        this.viewerCount = hello.viewerCount ?? hello.watchers;
        this.startWaitingDelay(hello.waitingDelaySeconds ?? 0);
        this.showTexts();
        await this.view.loadData(realm);
        if (isEvent && Number.isInteger(hello.mapId) && this.link) {
          await this.view.enterMap(this.link, {
            type: 'map',
            mapId: hello.mapId!,
            mapName: hello.mapName,
            mapNameVi: hello.mapNameVi,
            x: 128,
            y: 128,
            objectId: 0,
          });
        }
      },
      onMap: (map) => (this.link ? this.view.enterMap(this.link, map) : undefined),
      onCharacter: (message) => {
        this.waitingForFirstPicture = false;
        this.showTexts();
        return this.view.follow(message);
      },
      onMeta: (meta) => {
        if (typeof meta.viewerCount === 'number') this.viewerCount = meta.viewerCount;
        this.showTexts();
      },
      onEnd: (reason) => {
        this.disconnect();
        this.options.onEnd(reason);
      },
    };
    this.hello = null;
    this.viewerCount = undefined;
    this.link = new SpectatorLink(new WebSocket(wsUrl), events);
    clearInterval(this.pingTimer);
    if (isEvent) {
      this.pingTimer = setInterval(() => this.link?.sendPing(), EVENT_PING_INTERVAL_MS);
    }
    this.showTexts();
  }

  private startWaitingDelay(seconds: number): void {
    clearInterval(this.delayTimer);
    this.delayTimer = undefined;
    this.waitingDelayRemaining = seconds > 0 ? Math.ceil(seconds) : 0;
    this.waitingForFirstPicture = this.waitingDelayRemaining > 0;
    if (this.waitingDelayRemaining <= 0) return;
    this.delayTimer = setInterval(() => {
      if (this.waitingDelayRemaining <= 1) {
        this.waitingDelayRemaining = 0;
        clearInterval(this.delayTimer);
        this.delayTimer = undefined;
      } else {
        this.waitingDelayRemaining--;
      }
      this.showTexts();
    }, 1000);
  }

  private disconnect(): void {
    clearInterval(this.pingTimer);
    this.pingTimer = undefined;
    clearInterval(this.delayTimer);
    this.delayTimer = undefined;
    this.waitingDelayRemaining = 0;
    this.waitingForFirstPicture = false;
    this.view.stop();
    this.link?.close();
    this.link = null;
    this.hello = null;
    this.viewerCount = undefined;
    this.loading = null;
    this.view.disconnect();
    this.showTexts();
  }

  private async followLanguage(): Promise<void> {
    const wanted = this.options.getLanguage();
    if (wanted !== currentLanguage()) await setLanguage(wanted).catch(() => undefined);
    this.showTexts();
  }

  private showTexts(): void {
    const { hello, loading } = this;
    const isVi = currentLanguage() === 'vi';
    const activeWatchers = this.viewerCount ?? hello?.watchers;
    const count = activeWatchers !== undefined ? ` · ${activeWatchers}${hello?.maxWatchers ? `/${hello.maxWatchers}` : ''} ${tx('watchers')}` : '';
    const title = this.options.mode === 'event'
      ? (isVi ? (hello?.mapNameVi || this.options.eventTitle || hello?.mapName) : (hello?.mapName || this.options.eventTitle))
      : undefined;
    const parts: string[] = [];
    if (hello) {
      parts.push(title ? `${title} · ${tx('live')}` : tx('live'));
      if (count) parts.push(count.replace(/^ · /, ''));
      if (hello.isPvp || (hello.delaySeconds ?? 0) > 0) {
        parts.push(tx('pvpDelay').replace('{s}', String(hello.delaySeconds ?? 30)));
      }
      if (hello.healthHidden) parts.push(tx('hpHidden'));
    }
    this.line.textContent = parts.join(' · ');
    byId('liveTurn').textContent = document.fullscreenElement && window.matchMedia('(pointer: coarse) and (orientation: portrait)').matches ? tx('turn') : '';
    this.notice.textContent = !hello
      ? tx('connecting')
      : loading
        ? `${mapName(loading.map)} ${Math.round(loading.progress * 100)}%`
        : this.waitingDelayRemaining > 0
          ? tx('startsIn').replace('{s}', String(this.waitingDelayRemaining))
          : this.waitingForFirstPicture
            ? tx('waitingPicture')
            : '';
    setLabel(this.fullscreen, document.fullscreenElement ? tx('leaveFullscreen') : tx('fullscreen'));
    setLabel(this.sound, this.soundOn ? tx('soundOff') : tx('soundOn'));
  }
}

function setLabel(button: HTMLButtonElement, text: string): void {
  button.firstElementChild!.textContent = text;
  button.title = text;
}

/** The game's own empty button: three pictures under each other (normal, pointed at, pressed). */
async function dressButtons(): Promise<void> {
  const picture = await loadImage('/data/Interface/newui_btn_empty.tga');
  if (picture) document.documentElement.style.setProperty('--button', `url(${picture.toDataURL()})`);
}

/** The options on the frame's element; null when this page isn't in the account page's frame. */
function optionsOfFrame(): LiveWatchOptions | null {
  try {
    return (window.frameElement as LiveWatchFrame | null)?.hnmoLiveWatch ?? null; // null for a frame of another site
  } catch {
    return null;
  }
}

async function start(): Promise<void> {
  const options = optionsOfFrame();
  if (!options) return;
  loadThemeFonts();
  await setLanguage(options.getLanguage()).catch(() => undefined);
  const canvas = byId<HTMLCanvasElement>('view');
  const renderer = createWebGLRenderer(canvas, () => new THREE.WebGLRenderer({ canvas, antialias: false }));
  if (!renderer) {
    const text = webglUnavailableText(savedLanguage());
    byId('liveNotice').textContent = `${text.heading}. ${text.lead}`;
    return;
  }
  void dressButtons();
  document.body.classList.add('watching');
  const quality = window.matchMedia('(pointer: coarse)').matches ? WATCH_QUALITY.phone : WATCH_QUALITY.computer;
  let page: LiveWatchPage | null = null;
  const view = new LiveWatchView({
    canvas, renderer, quality, names: byId('liveNames'),
    onProgress: (map, progress) => page?.progress(map, progress),
    onShown: () => page?.shown(),
  });
  page = new LiveWatchPage(options, view);
  (window as unknown as { __liveWatch: LiveWatchPage }).__liveWatch = page;
}

void start();
