// The stream of the live view (GET /portal/account/live/spectate), as the connection the game's modules read from (i311).
//
// It only receives. The modules of the game world call send() now and then (a ping, "ready" after a map change);
// here that does nothing: this class never hands the socket to anybody and never writes to it.

import type { PacketHandler } from '../net/connection.js';

export interface HelloMessage {
  type: 'hello';
  realm: string;
  character?: string;
  watchers?: number;
  maxWatchers?: number;
  /** Event-room spectator fields (AE contract: /portal/live-events/spectate). */
  roomId?: string;
  eventKind?: string;
  eventLevel?: number;
  mapId?: number;
  mapName?: string;
  mapNameVi?: string;
  clientVersion?: string;
  isPvp?: boolean;
  delaySeconds?: number;
  waitingDelaySeconds?: number;
  healthHidden?: boolean;
  viewerCount?: number;
  endsUtc?: string;
}
export interface MapMessage { type: 'map'; mapId: number; mapName?: string; mapNameVi?: string; x: number; y: number; objectId: number }
export interface CharacterMessage { type: 'character'; objectId: number; x: number; y: number }
export interface MetaMessage { type: 'meta'; viewerCount?: number }
export interface PongMessage { type: 'pong' }
export interface EndMessage { type: 'end'; reason: string }
export type StreamMessage = HelloMessage | MapMessage | CharacterMessage | MetaMessage | PongMessage | EndMessage;

export interface SpectatorEvents {
  onHello: (message: HelloMessage) => Promise<void> | void;
  /** The character is on this map now: the packets after it wait until the map is loaded. */
  onMap: (message: MapMessage) => Promise<void> | void;
  /** The character is another object on the same map now (it came back, or went on offline). */
  onCharacter: (message: CharacterMessage) => void;
  /** Optional room metadata update (viewer count). */
  onMeta?: (message: MetaMessage) => void;
  /** The view is over; called once, never after close(). */
  onEnd: (reason: string) => void;
}

/** The part of a WebSocket this needs: optional send for event-room heartbeat ping only. */
export interface ReceiveSocket {
  binaryType: string;
  onmessage: ((event: MessageEvent<ArrayBuffer | string>) => void) | null;
  onclose: ((event: CloseEvent) => void) | null;
  send?(data: string): void;
  close(): void;
}

/** Builds the same-origin WebSocket URL for a host-local 3D live event room. */
export function buildEventSpectateUrl(realm: string, roomId: string, baseHref = 'http://localhost/'): string {
  const url = new URL('/portal/live-events/spectate', baseHref);
  url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
  url.searchParams.set('realm', realm);
  url.searchParams.set('roomId', roomId);
  return url.toString();
}

/** Room summary returned by `GET /portal/live-events/rooms?realm={realm}` (AE contract). */
export interface EventRoomSummary {
  roomId: string;
  eventKind: string;
  eventLevel?: number;
  serverId?: number;
  mapId?: number;
  mapName?: string;
  mapNameVi?: string;
  viewerCount?: number;
  isPvp?: boolean;
  delaySeconds?: number;
  healthHidden?: boolean;
  endsUtc?: string;
}

/** Matches an event snapshot to a live 3D room from `/portal/live-events/rooms`, comparing `serverId` when both specify it. */
export function matchEventRoom(
  rooms: readonly EventRoomSummary[],
  ev: { eventType: string; gameLevel: number; serverId?: number },
): EventRoomSummary | undefined {
  return rooms.find((r) => {
    if (r.eventKind !== ev.eventType || r.eventLevel !== ev.gameLevel) return false;
    if (typeof ev.serverId === 'number' && typeof r.serverId === 'number') {
      return r.serverId === ev.serverId;
    }
    return true;
  });
}

/** Fetches the live 3D event room list from the host-local `/portal/live-events/rooms` endpoint. */
export async function fetchLiveEventRooms(
  realm: string,
  fetchImpl: typeof fetch = fetch,
): Promise<{ enabled: boolean; rooms: EventRoomSummary[]; error?: string }> {
  try {
    const url = `/portal/live-events/rooms?realm=${encodeURIComponent(realm)}`;
    const response = await fetchImpl(url, { credentials: 'same-origin' });
    if (response.status === 403) return { enabled: false, rooms: [], error: 'feature_disabled' };
    if (response.status === 401) return { enabled: false, rooms: [], error: 'unauthorized' };
    if (!response.ok) return { enabled: false, rooms: [], error: `http_${response.status}` };
    const payload = await response.json() as EventRoomSummary[] | { enabled?: boolean; rooms?: EventRoomSummary[] };
    const rawList = Array.isArray(payload) ? payload : Array.isArray(payload?.rooms) ? payload.rooms : [];
    const rooms = rawList.filter((r) => typeof r?.roomId === 'string');
    const enabled = Array.isArray(payload) ? true : payload?.enabled !== false;
    return { enabled, rooms };
  } catch {
    return { enabled: false, rooms: [], error: 'network_error' };
  }
}

/** Localized EN/VI message for event spectator close/end reasons (`too_slow`, `disabled`, etc.). */
export function liveEventEndMessage(reason: string | undefined, lang: 'en' | 'vi'): string {
  const vi = lang === 'vi';
  switch (reason) {
    case 'too_slow':
      return vi
        ? 'Kết nối quá chậm nên đã ngắt phiên xem 3D. Bấm lại để xem tiếp.'
        : 'Connection was too slow and the 3D stream closed. Click again to reconnect.';
    case 'disabled':
    case 'feature_disabled':
      return vi
        ? 'Chủ server đã tắt tính năng xem sự kiện trực tiếp.'
        : 'The host turned off live event viewing.';
    case 'disconnected':
      return vi
        ? 'Chủ server đã ngắt kết nối phòng xem trực tiếp.'
        : 'The host disconnected this live viewing room.';
    case 'room_ended':
      return vi
        ? 'Sự kiện trong phòng này đã kết thúc.'
        : 'This event room has ended.';
    case 'cap_reached':
      return vi
        ? 'Đã đạt giới hạn người xem, vui lòng thử lại sau.'
        : 'Viewer limit reached, try again later.';
    case 'unauthorized':
      return vi
        ? 'Bạn cần đăng nhập để xem sự kiện trực tiếp.'
        : 'Please sign in to watch live events.';
    case 'room_not_found':
      return vi
        ? 'Phòng sự kiện không còn hoạt động.'
        : 'This event room is no longer active.';
    case 'read_only':
      return vi
        ? 'Chế độ chỉ xem đã đóng do yêu cầu không hợp lệ.'
        : 'Read-only stream closed due to a disallowed message.';
    default:
      return vi
        ? 'Đã kết thúc phiên xem 3D.'
        : 'Live 3D viewing ended.';
  }
}

/** The stream carries every header as C1 or C2; the game sends these two as C3 and its modules ask for that. */
const SENT_AS_C3: ReadonlySet<number> = new Set([0x19, 0x1e]);

/** What the page tells when the stream closed before its first message (a WebSocket can't read why). */
export const UNAVAILABLE = 'spectator_stream_unavailable';

/** Reads a text message of the stream; anything unknown is null. */
export function parseStreamMessage(text: string): StreamMessage | null {
  let value: unknown;
  try { value = JSON.parse(text); } catch { return null; }
  if (!value || typeof value !== 'object') return null;
  const message = value as Record<string, unknown>;
  const numbers = (...names: string[]): boolean => names.every((name) => Number.isInteger(message[name]));
  switch (message.type) {
    case 'hello': return typeof message.realm === 'string' ? value as HelloMessage : null;
    case 'map': return numbers('mapId', 'x', 'y', 'objectId') ? value as MapMessage : null;
    case 'character': return numbers('x', 'y', 'objectId') ? value as CharacterMessage : null;
    case 'meta': return value as MetaMessage;
    case 'pong': return value as PongMessage;
    case 'end': return typeof message.reason === 'string' ? value as EndMessage : null;
    default: return null;
  }
}

/** The packet with the header the game's modules expect. */
export function asSentByGame(bytes: Uint8Array): Uint8Array {
  if (bytes[0] === 0xc1 && SENT_AS_C3.has(bytes[2])) bytes[0] = 0xc3;
  return bytes;
}

const isMap = (item: Uint8Array | StreamMessage): boolean => !(item instanceof Uint8Array) && item.type === 'map';

export class SpectatorLink {
  closed = false;
  private readonly handlers = new Set<PacketHandler>();
  private queue: (Uint8Array | StreamMessage)[] = [];
  private pumping = false;
  private greeted = false;

  constructor(private readonly socket: ReceiveSocket, private readonly events: SpectatorEvents) {
    socket.binaryType = 'arraybuffer';
    socket.onmessage = (event) => this.receive(event.data);
    socket.onclose = (event) => this.lost(event.reason);
  }

  onPacket(handler: PacketHandler): () => boolean {
    this.handlers.add(handler);
    return () => this.handlers.delete(handler);
  }

  /** Watching only: nothing is ever sent. */
  send(): void { /* see the top of the file */ }

  /** Watching only: nothing is ever sent. */
  sendBytes(): void { /* see the top of the file */ }

  /** Sends the only permitted read-only client frame (`{"type":"ping"}`) for event rooms. */
  sendPing(): void {
    if (this.closed) return;
    try { this.socket.send?.('{"type":"ping"}'); } catch { /* ignore closed socket */ }
  }

  /** Ends the view from this side; onEnd isn't called. */
  close(): void {
    if (this.closed) return;
    this.closed = true;
    this.queue = [];
    this.handlers.clear();
    this.socket.onmessage = null;
    this.socket.onclose = null;
    this.socket.close();
  }

  private receive(data: ArrayBuffer | string): void {
    if (this.closed) return;
    const item = typeof data === 'string' ? parseStreamMessage(data) : new Uint8Array(data);
    if (!item || (item instanceof Uint8Array && item.length < 3)) return;
    if (!(item instanceof Uint8Array) && item.type === 'hello') this.greeted = true;
    this.queue.push(item);
    void this.pump();
  }

  // One after the other, in the order of the stream: what comes while a map loads waits for it.
  private async pump(): Promise<void> {
    if (this.pumping) return;
    this.pumping = true;
    try {
      while (this.queue.length && !this.closed) {
        const item = this.queue.shift()!;
        if (item instanceof Uint8Array) { this.dispatch(asSentByGame(item)); continue; }
        if (item.type === 'hello') await this.events.onHello(item);
        else if (item.type === 'character') this.events.onCharacter(item);
        else if (item.type === 'meta') this.events.onMeta?.(item);
        else if (item.type === 'pong') { /* keepalive acknowledgement */ }
        else if (item.type === 'end') { this.end(item.reason); return; }
        else await this.events.onMap(this.newestMap(item));
      }
    } catch (error) {
      console.error('The live view stopped', error);
      this.end('error');
    } finally {
      this.pumping = false;
    }
  }

  /** The character may have left the map again while an earlier one loaded: then only its newest map is worth loading. */
  private newestMap(map: MapMessage): MapMessage {
    let at = this.queue.length - 1;
    while (at >= 0 && !isMap(this.queue[at])) at--;
    if (at < 0) return map;
    const newest = this.queue[at] as MapMessage;
    this.queue.splice(0, at + 1);
    return newest;
  }

  private dispatch(bytes: Uint8Array): void {
    for (const handler of this.handlers) {
      try { handler(bytes); } catch (error) { console.error('Packet of the live view not handled', bytes[2], error); }
    }
  }

  private lost(reason: string): void {
    if (this.closed) return;
    // A normal end is already in the queue as a message; it is read after what came before it.
    if (this.queue.some((item) => !(item instanceof Uint8Array) && item.type === 'end')) return;
    this.end(!this.greeted ? UNAVAILABLE : reason && reason !== 'end' ? reason : 'server');
  }

  private end(reason: string): void {
    if (this.closed) return;
    this.close();
    this.events.onEnd(reason);
  }
}
