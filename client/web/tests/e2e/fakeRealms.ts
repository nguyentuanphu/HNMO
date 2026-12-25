// Four game realms played by the test itself (page.routeWebSocket): each has its connect server and one game server,
// a one-character account and a world to stand in. For tests that need a server to refuse, vanish or fall silent.
// Only the page's own files are asked of the web server under test.
import type { Page, WebSocketRoute } from '@playwright/test';
import { read, write, type PacketValues } from '../../src/net/packets.js';

export type Realm = 's6' | 's9' | 'arena' | 'classic';
export const REALMS: readonly Realm[] = ['s6', 's9', 'arena', 'classic'];
const CONNECT_PORT: Record<Realm, number> = { s6: 44406, s9: 44506, arena: 44606, classic: 44706 };
const GAME_PORT: Record<Realm, number> = { s6: 55901, s9: 56001, arena: 56101, classic: 56201 };
export const HERO = 'Wayfarer';
const ACCOUNT = 'test2';
export const LOGIN_OK = 1;
export const LOGIN_ALREADY = 3;
export const LOGIN_FULL = 4;
export const LOGIN_BLOCKED = 5;

/** The connect server's list with its one game server (write() makes no lists). */
function serverList(): Buffer {
  return Buffer.from([0xc2, 0, 11, 0xf4, 0x06, 0, 1, 0, 0, 10, 0]);
}

/** The account's one character (CharacterListExtended): a level 50 knight without equipment. */
function characterList(): Buffer {
  const bytes = Buffer.alloc(8 + 44);
  bytes.set([0xc1, bytes.length, 0xf3, 0x00, 0, 0, 1, 0]);
  bytes.write(HERO, 9, 'latin1');
  bytes.writeUInt16LE(50, 20);
  bytes.fill(0xff, 23, 50);
  bytes[23] = 0x10;
  return bytes;
}

export class FakeRealms {
  /** Realms whose game server is gone. */
  readonly away = new Set<Realm>();
  /** Realms whose connect server is gone. */
  readonly connectAway = new Set<Realm>();
  /** The answer to a login. */
  loginAnswer = LOGIN_OK;
  /** The realms logged in to, in order. */
  readonly logins: Realm[] = [];
  /** The characters that entered the world, in order. */
  readonly entered: string[] = [];
  /** The website session: tickets are given, refused (401), or the website doesn't answer. */
  website: 'open' | 'signed-out' | 'gone' = 'open';
  tickets = 0;
  private games: WebSocketRoute[] = [];

  /** The server or the network drops the open game connections. */
  drop(): void { for (const ws of this.games.splice(0)) void ws.close(); }

  /** Something of the game server, to the page. */
  send(name: string, values: PacketValues = {}): void { this.push(this.games.at(-1)!, 'ServerToClient', name, values); }

  /** The relay's sign of life (bridge, /relay?beat=1). */
  beat(): void { this.games.at(-1)!.send('beat'); }

  private push(ws: WebSocketRoute, group: string, name: string, values: PacketValues): void { ws.send(Buffer.from(write(group, name, values))); }

  open(ws: WebSocketRoute): void {
    const port = Number(new URL(ws.url()).searchParams.get('port'));
    const lobby = REALMS.find((r) => CONNECT_PORT[r] === port);
    if (lobby) { this.openLobby(ws, lobby); return; }
    const realm = REALMS.find((r) => GAME_PORT[r] === port);
    if (!realm || this.away.has(realm)) { void ws.close(); return; }
    this.games.push(ws);
    ws.onMessage((message) => this.game(ws, realm, Buffer.from(message)));
    this.push(ws, 'ServerToClient', 'GameServerEntered', { Success: true, PlayerId: 0x200, VersionString: '20404' });
  }

  private openLobby(ws: WebSocketRoute, realm: Realm): void {
    if (this.connectAway.has(realm)) { void ws.close(); return; }
    ws.onMessage((message) => {
      const bytes = Buffer.from(message);
      if (bytes[2] !== 0xf4) return;
      if (bytes[3] === 0x03) this.push(ws, 'ConnectServer', 'ConnectionInfo', { IpAddress: '127.0.0.1', Port: GAME_PORT[realm] });
      else ws.send(serverList());
    });
    this.push(ws, 'ConnectServer', 'Hello', {});
  }

  private game(ws: WebSocketRoute, realm: Realm, bytes: Buffer): void {
    const code = bytes[2], sub = bytes[3];
    if (code === 0xf5 && sub === 0x24) {
      this.logins.push(realm);
      this.push(ws, 'ServerToClient', 'LoginResponse', { Success: this.loginAnswer });
    } else if (code === 0xf3 && sub === 0x00) {
      ws.send(characterList());
    } else if (code === 0xf3 && sub === 0x03) {
      this.entered.push(read<{ Name: string }>('ClientToServer', 'SelectCharacter', new Uint8Array(bytes)).Name);
      this.push(ws, 'ServerToClient', 'CharacterInformationExtended', {
        X: 135, Y: 125, MapId: 0, CurrentHealth: 100, MaximumHealth: 100, CurrentMana: 50, MaximumMana: 50, Money: 1000,
      });
    }
  }
}

/** Puts the four realms behind the page. */
export async function fakeRealms(page: Page): Promise<FakeRealms> {
  const realms = new FakeRealms();
  const ready = { state: 'ready', ready: true };
  await page.route('**/data/seasons.json', (route) => route.fulfill({ json: {
    s6: true, s9: true, arena: true, classic: true, connect: CONNECT_PORT, chat: {}, realms: { s6: ready, s9: ready, arena: ready, classic: ready },
  } }));
  await page.route('**/website/settings*', (route) => route.fulfill({ json: { requireWebsiteLogin: false, connectServerPort: CONNECT_PORT.s6 } }));
  await page.route('**/website/data*', (route) => route.fulfill({ json: { worlds: [], servers: [] } }));
  await page.route('**/portal/login-ticket', (route) => {
    if (realms.website === 'gone') return route.abort('failed');
    if (realms.website === 'signed-out') return route.fulfill({ status: 401, json: { error: 'login' } });
    realms.tickets++;
    return route.fulfill({ json: { loginName: ACCOUNT, ticket: `fixture-${realms.tickets}`, expiresInSeconds: 60 } });
  });
  await page.routeWebSocket(/\/relay/, (ws) => { realms.open(ws); });
  return realms;
}

/** Comes in from the website's "Play" for a realm; its one server is entered by itself. */
export async function enterRealm(page: Page, realm: Realm): Promise<void> {
  await page.goto(`/index.html#ticket=fixture-0&account=${ACCOUNT}&season=${realm}`);
  await page.waitForSelector('#characters .choice[data-slot]', { state: 'attached', timeout: 120_000 });
}

/** On into the world with the one character. */
export async function enterFakeWorld(page: Page): Promise<void> {
  await page.locator('#characters .choice[data-slot]').first().dispatchEvent('click');
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 240_000 });
}
