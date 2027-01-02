// The login flow of the client (Scenes/LoginScene, CharacterScene): server list from
// the connect server, then login and character list on the chosen game server.

import { deviceId } from '../deviceId.js';
import { currentLanguage, localText, translate } from '../i18n.js';
import { Connection, ConnectionError } from './connection.js';
import type { ServerAddress } from './connection.js';
import { read } from './packets.js';
import type { PacketValues } from './packets.js';
import { PACKETS } from './packets.generated.js';
import { parseAppearance } from '../game/items.js';

// The client identity the desktop client sends (Network/Server/WSclient.cpp: Version, Serial).
const CLIENT_VERSION = new TextEncoder().encode('20404');
const CLIENT_SERIAL = new TextEncoder().encode('k1Pk2jcET48mxL3b');
const XOR3_KEYS = [0xfc, 0xcf, 0xab];
const USERNAME_BYTES = 10;
const PASSWORD_BYTES = 20;
const LOGIN_OK = 1;

/** A game server of the connect server's list. */
export interface ServerListEntry {
  id: number;
  /** Load in percent. */
  load: number;
}

/** A character of the account's character list. */
export interface CharacterListEntry {
  slot: number;
  name: string;
  level: number;
  /** Index into CLASSES. */
  classIndex: number;
  /** A third class (the desktop's IsMasterLevel): the server's class number is odd for those. */
  master?: boolean;
  /** The server's class number (the appearance's first byte: second and third classes too). */
  classNumber?: number;
  equipment: ReturnType<typeof parseAppearance>['equipment'];
}

// The answers this file reads, with the fields it uses (packets.generated.js has them all).
interface ServerListResponse extends PacketValues { Servers: { ServerId: number; LoadPercentage: number }[] }
interface ConnectionInfo extends PacketValues { IpAddress: string; Port: number }
interface GameServerEntered extends PacketValues { PlayerId: number }
interface LoginResponse extends PacketValues { Success: number }
interface CharacterList extends PacketValues {
  /** CharacterCreationUnlockFlags (read as its number, or a name when the reader names enums). */
  UnlockFlags?: number | string;
  Characters: { SlotIndex: number; Name: string; Level: number; Appearance: Uint8Array }[];
}

/** The answer to CreateCharacter. */
export interface CharacterCreated extends PacketValues {
  Success: boolean;
  CharacterName: string;
  CharacterSlot: number;
  Level: number;
  Class: number;
}

/** The character's state on entering the world (CharacterInformationExtended); more fields than these are read. */
export interface CharacterInformation extends PacketValues {
  X: number;
  Y: number;
  MapId: number;
}

export const LOGIN_INVALID_PASSWORD = 0;
export const LOGIN_ALREADY_CONNECTED = 3;
export const LOGIN_SERVER_FULL = 4;
export const LOGIN_CONNECTION_ERROR = 7;
export const LOGIN_NO_CHARGE_INFO = 9;
export const LOGIN_SUBSCRIPTION_OVER = 10;

export class LoginRefusedError extends Error {
  readonly code: number;

  /** hasNotice: the message is the server's own (a ban), not the code's. */
  constructor(code: number, message: string, readonly hasNotice = false) {
    super(message);
    this.name = 'LoginRefusedError';
    this.code = code;
  }

  get isVipRefusal(): boolean {
    return this.code === LOGIN_NO_CHARGE_INFO || this.code === LOGIN_SUBSCRIPTION_OVER;
  }
}

const LOGIN_RESULTS: Record<number, string> = {
  0: 'Account or password is incorrect.',
  1: 'OK',
  2: 'That account doesn\'t exist.',
  3: 'This account is already logged in.',
  4: 'The server is full.',
  5: 'This account is blocked.',
  6: 'Your client version is too old for this server.',
  8: 'Too many failed logins. Try again later.',
};

export function loginResultMessage(code: number): string {
  const vi = currentLanguage() === 'vi';
  if (code === LOGIN_INVALID_PASSWORD) {
    return vi
      ? 'Sai tài khoản hoặc mật khẩu.'
      : 'Account or password is incorrect.';
  }
  if (code === LOGIN_CONNECTION_ERROR) {
    return vi
      ? 'Thế giới hiện đang bận. Vui lòng thử lại sau.'
      : 'The world is busy right now. Please try again later.';
  }
  if (code === LOGIN_NO_CHARGE_INFO) {
    return vi
      ? 'Season này chỉ dành cho thành viên VIP.'
      : 'This season is for VIP members only.';
  }
  if (code === LOGIN_SUBSCRIPTION_OVER) {
    return vi
      ? 'Thời hạn VIP của bạn đã hết.'
      : 'Your VIP access has expired.';
  }
  const message = LOGIN_RESULTS[code];
  if (message) return localText(message);
  return vi ? `Từ chối đăng nhập (mã ${code}).` : `Login refused (code ${code}).`;
}

function xor3Field(text: string, length: number): Uint8Array {
  const bytes = new Uint8Array(length);
  bytes.set(new TextEncoder().encode(text).subarray(0, length));
  for (let i = 0; i < length; i++) bytes[i] ^= XOR3_KEYS[i % 3];
  return bytes;
}

function packetOf(group: string, name: string): [code: number, subCode: number | undefined] {
  const packet = PACKETS[group].packets[name];
  return [packet.code, packet.hasSubCode ? packet.subCode : undefined];
}

// Asks the connect server for its game servers.
export async function fetchServerList(relayUrl: string, connectServer: ServerAddress): Promise<ServerListEntry[]> {
  const connection = await new Connection(relayUrl, { ...connectServer, encrypted: false }).open();
  try {
    await connection.waitFor(...packetOf('ConnectServer', 'Hello'));
    const list = await connection.request<ServerListResponse>('ConnectServer', 'ServerListRequest', {}, 'ConnectServer', 'ServerListResponse');
    return list.Servers.map((server) => ({ id: server.ServerId, load: server.LoadPercentage }));
  } finally {
    connection.close();
  }
}

export async function fetchGameServerAddress(relayUrl: string, connectServer: ServerAddress, serverId: number, signal?: AbortSignal): Promise<ServerAddress> {
  return withProbeAbort(new Connection(relayUrl, { ...connectServer, encrypted: false }), signal, async (connection) => {
    await connection.open();
    await connection.waitFor(...packetOf('ConnectServer', 'Hello'));
    const info = await connection.request<ConnectionInfo>('ConnectServer', 'ConnectionInfoRequest', { ServerId: serverId }, 'ConnectServer', 'ConnectionInfo');
    return { host: info.IpAddress, port: info.Port };
  });
}

/**
 * Runs `work` on a short-lived connection (a probe, an address lookup): `signal` aborting (Cancel) or `timeoutMs` ends it at
 * once, and the connection is always closed and the listener removed, whatever happened (a socket that closes before it opens
 * rejects open(), so nothing hangs).
 */
export async function withProbeAbort<T>(connection: Connection, signal: AbortSignal | undefined, work: (connection: Connection) => Promise<T>, timeoutMs = 0): Promise<T> {
  if (signal?.aborted) { connection.close(); throw new DOMException('Aborted', 'AbortError'); }
  let onAbort: (() => void) | undefined;
  let timer: ReturnType<typeof setTimeout> | undefined;
  const ended = new Promise<never>((_, reject) => {
    if (signal) {
      onAbort = () => reject(new DOMException('Aborted', 'AbortError'));
      signal.addEventListener('abort', onAbort, { once: true });
    }
    if (timeoutMs > 0) timer = setTimeout(() => reject(new ConnectionError('Connection was temporarily interrupted. Please check your network and try again.')), timeoutMs);
  });
  ended.catch(() => undefined);
  const task = work(connection);
  task.catch(() => undefined);
  try {
    return await Promise.race([task, ended]);
  } finally {
    if (signal && onAbort) signal.removeEventListener('abort', onAbort);
    clearTimeout(timer);
    connection.close();
  }
}

export interface BanNoticePayload {
  kind?: string;
  reasonEn?: string;
  reasonVi?: string;
  expiresAtUtc?: string | null;
  permanent?: boolean;
  sydneyEn?: string;
  sydneyVi?: string;
  messageEn?: string;
  messageVi?: string;
}

export function formatBanNoticeMessage(payload: BanNoticePayload): string {
  const isVi = currentLanguage() === 'vi';
  const direct = isVi ? payload.messageVi : payload.messageEn;
  if (direct && direct.trim()) return direct;
  const reason = (isVi ? payload.reasonVi : payload.reasonEn) ?? payload.reasonEn ?? payload.reasonVi ?? '';
  const until = (isVi ? payload.sydneyVi : payload.sydneyEn) ?? (payload.permanent ? (isVi ? 'Vĩnh viễn' : 'Permanent') : (payload.expiresAtUtc ?? ''));
  return isVi ? `Tài khoản bị hạn chế (${until}). Lý do: ${reason}` : `Access blocked (${until}). Reason: ${reason}`;
}

function attachBanNoticeWatcher(connection: Connection): () => string | null {
  let latest: string | null = null;
  connection.onPacket((bytes) => {
    if (bytes.length < 7 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x29) return;
    try {
      const parsed = read<{ Json: string }>('ServerToClient', 'HnmoBanNotice', bytes);
      const data = JSON.parse(parsed.Json) as BanNoticePayload;
      latest = formatBanNoticeMessage(data);
    } catch { /* ignore malformed notice */ }
  });
  return () => latest;
}

// Opens the game server connection and logs in. Resolves with the open connection.
export async function login(relayUrl: string, gameServer: ServerAddress, username: string, password: string): Promise<Connection> {
  const connection = new Connection(relayUrl, { ...gameServer, encrypted: true });
  const getBanNotice = attachBanNoticeWatcher(connection);
  const entered = connection.waitFor(...packetOf('ServerToClient', 'GameServerEntered'));
  await connection.open();
  const welcome = read<GameServerEntered>('ServerToClient', 'GameServerEntered', await entered);
  sendDeviceId(connection);
  const response = await connection.request<LoginResponse>('ClientToServer', 'LoginLongPassword', {
    Username: xor3Field(username, USERNAME_BYTES),
    Password: xor3Field(password, PASSWORD_BYTES),
    TickCount: Math.floor(performance.now()) >>> 0,
    ClientVersion: CLIENT_VERSION,
    ClientSerial: CLIENT_SERIAL,
  }, 'ServerToClient', 'LoginResponse');
  if (response.Success !== LOGIN_OK) {
    connection.close();
    const notice = getBanNotice();
    throw new LoginRefusedError(response.Success, notice ?? loginResultMessage(response.Success), notice !== null);
  }
  connection.playerId = welcome.PlayerId;
  return connection;
}

// Opens the game server connection and logs in with a one-time website ticket.
export async function loginWithTicket(relayUrl: string, gameServer: ServerAddress, username: string, ticket: string): Promise<Connection> {
  const connection = new Connection(relayUrl, { ...gameServer, encrypted: true });
  const getBanNotice = attachBanNoticeWatcher(connection);
  const entered = connection.waitFor(...packetOf('ServerToClient', 'GameServerEntered'));
  await connection.open();
  const welcome = read<GameServerEntered>('ServerToClient', 'GameServerEntered', await entered);
  sendDeviceId(connection);
  const response = await connection.request<LoginResponse>('ClientToServer', 'HnmoTicketLogin', {
    Username: username,
    Ticket: ticket,
  }, 'ServerToClient', 'LoginResponse');
  if (response.Success !== LOGIN_OK) {
    connection.close();
    // A ticket has no password: "wrong password" would send the player to the wrong fix (a ban notice still goes first).
    const notice = getBanNotice();
    throw new LoginRefusedError(response.Success, notice ?? (response.Success === 0 ? ticketRefusedMessage() : loginResultMessage(response.Success)), notice !== null);
  }
  connection.playerId = welcome.PlayerId;
  return connection;
}

// Tells the server which browser this is before the login, for the window limit per computer. Unknown stays unsaid.
function sendDeviceId(connection: Connection): void {
  const id = deviceId();
  if (id) connection.send('ClientToServer', 'HnmoClientDevice', { DeviceId: id });
}

function ticketRefusedMessage(): string {
  return currentLanguage() === 'vi'
    ? 'Vé vào game đã hết hạn hoặc không còn hợp lệ. Hãy vào lại từ trang web.'
    : 'Your game entry ticket has expired or is no longer valid. Enter again from the website.';
}

// Character classes by the server's class number >> 2, with the body set the client draws.
export const CLASSES = ['Dark Wizard', 'Dark Knight', 'Fairy Elf', 'Magic Gladiator', 'Dark Lord', 'Summoner', 'Rage Fighter'];

const CLASS_TIER_NAMES_EN: readonly (readonly [string, string, string])[] = [
  ['Dark Wizard', 'Soul Master', 'Grand Master'],
  ['Dark Knight', 'Blade Knight', 'Blade Master'],
  ['Fairy Elf', 'Muse Elf', 'High Elf'],
  ['Magic Gladiator', 'Magic Gladiator', 'Duel Master'],
  ['Dark Lord', 'Dark Lord', 'Lord Emperor'],
  ['Summoner', 'Bloody Summoner', 'Dimension Master'],
  ['Rage Fighter', 'Rage Fighter', 'Fist Master'],
];

/** Raw server class byte for a class's 3rd-class evolution (3/7/11/23 for DW/DK/Elf/SUM; 13/17/25 for MG/DL/RF). */
export function thirdClassNumber(baseClass: number): number {
  return (baseClass << 2) | (baseClass === 3 || baseClass === 4 || baseClass === 6 ? 1 : 3);
}

/** Class evolution step from raw server class byte: 0 = 1st, 1 = 2nd, 2 = 3rd. */
export function classStepFromNumber(classNumber: number | undefined): 0 | 1 | 2 {
  const raw = typeof classNumber === 'number' && Number.isFinite(classNumber) && classNumber >= 0 ? classNumber : 0;
  return (raw & 1) !== 0 ? 2 : (raw & 2) !== 0 ? 1 : 0;
}

/** Real class name (1st, 2nd, or 3rd class) in EN/VI via i18n/vi.json from the server's raw class byte (e.g. 10 -> Muse Elf). */
export function classDisplayName(classNumber: number | undefined, fallbackBaseClass = 0, lang: string = currentLanguage()): string {
  const raw = typeof classNumber === 'number' && Number.isFinite(classNumber) && classNumber >= 0
    ? classNumber
    : fallbackBaseClass << 2;
  const base = Math.min(Math.max(raw >> 2, 0), CLASS_TIER_NAMES_EN.length - 1);
  const tier = classStepFromNumber(raw);
  const english = CLASS_TIER_NAMES_EN[base]![tier]!;
  return lang === 'vi' ? (translate(english) ?? english) : english;
}

export function classOfAppearance(appearance: ArrayLike<number> | undefined): number {
  const baseClass = (appearance?.[0] ?? 0) >> 2;
  return Math.min(baseClass, CLASSES.length - 1);
}

/**
 * The classes the account may create, from the character list's UnlockFlags (CharacterCreationUnlockFlags: Summoner 1,
 * Dark Lord 2, Magic Gladiator 4, Rage Fighter 8), as the desktop's CharMakeWin reads its card bits: Dark Wizard,
 * Dark Knight and Fairy Elf always, the others only with their flag, as the server accepts them.
 */
export function creatableClasses(unlockFlags: number, season?: string): boolean[] {
  if (season === 'classic') {
    return [true, true, true, (unlockFlags & 4) !== 0, false, false, false];
  }
  return [true, true, true, (unlockFlags & 4) !== 0, (unlockFlags & 2) !== 0, (unlockFlags & 1) !== 0, (unlockFlags & 8) !== 0];
}

/** The account's class unlock flags of the last character list (CharacterListExtended.UnlockFlags). */
export let lastUnlockFlags = 0;

export async function fetchCharacters(connection: Connection): Promise<CharacterListEntry[]> {
  const list = await connection.request<CharacterList>('ClientToServer', 'RequestCharacterList', { Language: 0 }, 'ServerToClient', 'CharacterListExtended');
  lastUnlockFlags = typeof list.UnlockFlags === 'number' ? list.UnlockFlags : 0;
  return list.Characters.map((character) => ({
    slot: character.SlotIndex,
    name: character.Name,
    level: character.Level,
    classIndex: classOfAppearance(character.Appearance),
    master: ((character.Appearance?.[0] ?? 0) & 1) === 1,
    classNumber: character.Appearance?.[0] ?? 0,
    equipment: parseAppearance(character.Appearance).equipment,
  }));
}

/** Server CharacterNameRegex default (`^[a-zA-Z0-9]{3,10}$`). */
export const CHARACTER_NAME_PATTERN = /^[A-Za-z0-9]{3,10}$/;

/** Strips characters outside [A-Za-z0-9] and caps at 10 chars, matching the server's character name rule. */
export function sanitizeCharacterNameInput(value: string): string {
  return value.replace(/[^A-Za-z0-9]/g, '').slice(0, 10);
}

/** Validates a character name against the server's rule; returns a localized error or null when valid. */
export function validateCharacterName(name: string, lang = 'en'): string | null {
  if (CHARACTER_NAME_PATTERN.test(name)) return null;
  return lang === 'vi'
    ? 'Tên nhân vật chỉ được dùng chữ cái và chữ số, 3–10 ký tự.'
    : 'Names can use only letters and numbers, 3–10 characters.';
}

const SERVER_MESSAGE_CODE = 0x0d;
const SERVER_MESSAGE_PREFIX = '000000000';
const SLIDE_NOTICE_TYPE_MIN = 10;

/**
 * Decodes a 0x0D ServerMessage or SlideNotice packet across all 4 realms:
 * SlideNotice (type >= 10, text at 13), Season > 0 ("000000000" prefix at 4..12), and Season 0 (unpadded bytes[4..]).
 */
export function decodeServerMessage(bytes: Uint8Array): string {
  if (bytes.length < 4 || (bytes[0] !== 0xc1 && bytes[0] !== 0xc3) || bytes[2] !== SERVER_MESSAGE_CODE) return '';
  if (bytes[3] >= SLIDE_NOTICE_TYPE_MIN) {
    return bytes.length > 13 ? (read<{ Message?: string }>('ServerToClient', 'SlideNotice', bytes).Message ?? '') : '';
  }
  const raw = read<{ Message?: string }>('ServerToClient', 'ServerMessage', bytes).Message ?? '';
  return raw.startsWith(SERVER_MESSAGE_PREFIX) ? raw.slice(SERVER_MESSAGE_PREFIX.length) : raw;
}

// Creates a character (CharacterScene / CharMakeWin). The class goes as the server's class
// number, four apart for each base class. Classes the account hasn't unlocked yet
// (e.g. Magic Gladiator) are refused by the server.
export async function createCharacter(connection: Connection, name: string, classIndex: number): Promise<CharacterCreated> {
  let serverReason: string | null = null;
  const [serverMsgCode] = packetOf('ServerToClient', 'ServerMessage');
  const unsubscribe = connection.onPacket((bytes) => {
    if (bytes.length < 4 || (bytes[0] !== 0xc1 && bytes[0] !== 0xc3) || bytes[2] !== serverMsgCode) return;
    try {
      const text = decodeServerMessage(bytes).trim();
      if (text) serverReason = text;
    } catch { /* ignore malformed server message */ }
  });
  try {
    const result = await connection.request<CharacterCreated>('ClientToServer', 'CreateCharacter', { Name: name, Class: classIndex * 4 }, 'ServerToClient', 'CharacterCreationSuccessful');
    if (result.Success !== true) {
      if (serverReason) {
        throw new Error(currentLanguage() === 'vi'
          ? `Server không tạo được nhân vật ${name}: ${serverReason}`
          : `The server didn't create ${name}: ${serverReason}`);
      }
      throw new Error(currentLanguage() === 'vi'
        ? `Server không tạo được nhân vật ${name}: tên có thể đã tồn tại hoặc không được phép, hoặc lớp nhân vật chưa được mở khóa.`
        : `The server didn't create ${name}: the name may already be taken or not allowed, or the class isn't unlocked yet.`);
    }
    return result;
  } finally {
    unsubscribe();
  }
}

/** How a delete ended (CharacterDeleteResult). */
export type CharacterDeleteOutcome = 'deleted' | 'wrongCode' | 'refused';

// Deletes a character with the account's security code (the desktop's SendDeleteCharacter after its second password
// box): F3 02 out, F3 02 CharacterDeleteResponse back.
export async function deleteCharacter(connection: Connection, name: string, securityCode: string): Promise<CharacterDeleteOutcome> {
  const answer = await connection.request<{ Result?: number | string }>('ClientToServer', 'DeleteCharacter', { Name: name, SecurityCode: securityCode }, 'ServerToClient', 'CharacterDeleteResponse');
  const result = answer.Result;
  if (result === 1 || result === 'Successful') return 'deleted';
  if (result === 2 || result === 'WrongSecurityCode') return 'wrongCode';
  return 'refused';
}

export async function enterWorld(connection: Connection, characterName: string): Promise<CharacterInformation> {
  const getBanNotice = attachBanNoticeWatcher(connection);
  try {
    return await connection.request<CharacterInformation>('ClientToServer', 'SelectCharacter', { Name: characterName }, 'ServerToClient', 'CharacterInformationExtended');
  } catch (error) {
    const notice = getBanNotice();
    if (notice) throw new Error(notice);
    throw error;
  }
}
