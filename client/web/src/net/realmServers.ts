// The server list of the start screen with its optional realms (Season 9, the Arena): Season 6.3's servers are there at
// once, each realm's column follows its discovery state (net/realmDiscovery.ts) and its own server list. The plain list,
// the World 74 window and the status bar all read this one object, so they agree.
//
// What it guarantees:
//  - a realm that is loading or unknown is never read as closed: with one Season 6.3 server left the choice is NOT made
//    for the player until every optional realm is known to be closed;
//  - a server of another realm is entered only after fresh metadata confirms its route (never from a stale view);
//  - a click is taken once (the check is awaited with the guard already set), and a late answer after dispose() is dropped.

import { REALM_KEYS, realmDiscovery, routeOf, type RealmDiscovery, type RealmKey, type RealmReason, type RealmState, type RealmView } from './realmDiscovery.js';

/** What the start screen needs to know of a server. */
export interface RealmServerBase {
  id: number;
  connect: { host: string; port: number };
  /** The column of an optional realm's server. */
  column?: 'arena';
  season: string;
}

/** What a column shows of its realm. */
export interface RealmColumnView {
  state: RealmState;
  stale: boolean;
  reason?: RealmReason;
}

interface RealmList<S> {
  port: number;
  status: 'loading' | 'ok' | 'failed';
  servers: S[];
}

export interface RealmServersOptions<S extends RealmServerBase> {
  discovery?: RealmDiscovery;
  /** Season 6.3's connect server (host and port the page already uses). */
  seasonSix: { host: string; port: number };
  /** Season 6.3's servers (their world's season may be 's9' by the website's data). */
  base: readonly S[];
  /** Reads a realm's server list from its connect server; rejects when it can't. */
  loadRealm: (key: RealmKey, route: { host: string; port: number }) => Promise<S[]>;
}

/** The realm a server belongs to by its own program (not by its world's season), or null for Season 6.3's program. */
export function realmOfServer(server: RealmServerBase, seasonSixPort: number): RealmKey | null {
  if (server.connect.port === seasonSixPort) return null;
  if (server.column === 'arena') return 'arena';
  if (server.season === 's9') return 's9';
  if (server.season === 'classic') return 'classic';
  return null;
}

export class RealmServers<S extends RealmServerBase> {
  private readonly discovery: RealmDiscovery;
  private readonly lists = new Map<RealmKey, RealmList<S>>();
  private readonly listeners = new Set<() => void>();
  private readonly stopWatch: () => void;
  private readonly unsubscribe: () => void;
  private disposed = false;
  private picking = false;
  private resolveChoice: (server: S) => void = () => undefined;
  /** Resolves with the server the player (or the single-server rule) chose. */
  readonly choice: Promise<S>;
  /** Why the last confirmation of a pick failed, shown until the next pick. */
  lastPickError: RealmReason | null = null;

  constructor(private readonly options: RealmServersOptions<S>) {
    this.discovery = options.discovery ?? realmDiscovery();
    this.choice = new Promise<S>((resolve) => { this.resolveChoice = resolve; });
    this.unsubscribe = this.discovery.subscribe(() => { this.onDiscovery(); });
    this.stopWatch = this.discovery.watch();
    this.onDiscovery();
  }

  /** The servers to list now: Season 6.3's, and each active realm's whose list matches the realm's current port. */
  servers(): S[] {
    const result = [...this.options.base];
    for (const key of REALM_KEYS) {
      const view = this.discovery.view(key);
      const list = this.lists.get(key);
      if (view.state === 'active' && list?.status === 'ok' && list.port === view.port) result.push(...list.servers);
    }
    return result;
  }

  /** What the realm's column shows: its discovery state, then its server list's. */
  realm(key: RealmKey): RealmColumnView {
    const view = this.discovery.view(key);
    if (view.state !== 'active') return { state: view.state, stale: view.stale, reason: view.reason };
    const list = this.lists.get(key);
    if (!list || list.port !== view.port || list.status === 'loading') return { state: 'loading', stale: view.stale };
    if (list.status === 'failed') return { state: 'unknown', stale: view.stale, reason: { kind: 'servers' } };
    return { state: 'active', stale: view.stale, reason: view.reason };
  }

  /** What Season 6.3's column shows: active when it has servers or discovery says active, disabled when closed. */
  seasonSix(): RealmColumnView {
    if (this.options.base.length > 0) return { state: 'active', stale: false };
    const s6 = this.discovery.seasonSixView();
    return { state: s6.state, stale: s6.stale, reason: s6.reason };
  }

  /** Whether every optional realm is known to be closed (not loading, not unknown, not a stale answer). */
  allClosed(): boolean {
    return REALM_KEYS.every((key) => { const v = this.discovery.view(key); return v.state === 'disabled' && !v.stale; });
  }

  /** The discovery's first answer (or failure) has come. */
  get settled(): boolean {
    return this.discovery.settled;
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  /** The Retry button: asks the web server again and loads the realm lists again. */
  retry(): void {
    if (this.disposed) return;
    for (const [key, list] of this.lists) if (list.status === 'failed') this.lists.delete(key);
    void this.discovery.refresh({ force: true });
    this.onDiscovery();
  }

  /** A choice has been made or is being confirmed (a click, or the single-server rule). */
  get decided(): boolean {
    return this.picking;
  }

  /** Waits until a secondary realm finishes initial discovery and server-list loading (or timeoutMs elapses). */
  waitForRealm(key: RealmKey, timeoutMs = 4_000): Promise<void> {
    if (this.disposed || this.realm(key).state !== 'loading') return Promise.resolve();
    return new Promise<void>((resolve) => {
      let timer: ReturnType<typeof setTimeout> | undefined;
      const done = () => {
        if (timer !== undefined) clearTimeout(timer);
        stop();
        resolve();
      };
      const stop = this.subscribe(() => {
        if (this.disposed || this.realm(key).state !== 'loading') done();
      });
      void this.choice.then(done);
      if (this.disposed || this.realm(key).state !== 'loading') { done(); return; }
      timer = setTimeout(done, timeoutMs);
    });
  }

  /** Season 6.3's server (or a realm's, once confirmed) chosen without the player's click (quick play, the single server). */
  private settle(server: S): void {
    if (this.disposed || this.picking) return;
    this.picking = true;
    this.resolveChoice(server);
  }

  /** The player chose a server. A realm's server needs fresh metadata first; one click is taken once. */
  pick(server: S): void {
    if (this.disposed || this.picking) return;
    const key = realmOfServer(server, this.options.seasonSix.port);
    if (!key) { this.settle(server); return; }
    this.picking = true; // before the await: a second click does nothing
    this.lastPickError = null;
    void this.discovery.requireFresh().then((fresh) => {
      if (this.disposed) return;
      const observation = fresh.fresh ? fresh.realms[key] : undefined;
      const route = routeOf(observation, this.options.seasonSix);
      if (route && route.port === server.connect.port) {
        this.resolveChoice(server);
        return;
      }
      this.picking = false;
      this.lastPickError = !fresh.fresh ? fresh.reason : observation?.kind === 'unknown' ? observation.reason : { kind: 'bad-schema' };
      this.notify();
    });
  }

  /**
   * With one Season 6.3 server and every optional realm known to be closed, or with Season 6.3 disabled and
   * exactly one optional realm server loaded while every realm is settled, there is nothing to choose.
   */
  private autoPick(): void {
    if (this.options.base.length === 1 && this.allClosed()) {
      this.settle(this.options.base[0]);
      return;
    }

    if (this.options.base.length === 0) {
      const s6 = this.discovery.seasonSixView();
      if (s6.state !== 'disabled' || s6.stale) return;
      const allReadyOrClosed = REALM_KEYS.every((key) => {
        const col = this.realm(key);
        return !col.stale && (col.state === 'disabled' || col.state === 'active');
      });
      if (!allReadyOrClosed) return;
      const list = this.servers();
      if (list.length === 1) this.pick(list[0]);
    }
  }

  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.unsubscribe();
    this.stopWatch();
    this.listeners.clear();
  }

  private notify(): void {
    if (this.disposed) return;
    for (const listener of [...this.listeners]) {
      try { listener(); } catch (error) { console.error(error); }
    }
  }

  private onDiscovery(): void {
    if (this.disposed) return;
    for (const key of REALM_KEYS) this.loadList(key, this.discovery.view(key));
    this.notify();
    this.autoPick();
  }

  private loadList(key: RealmKey, view: RealmView): void {
    if (view.state !== 'active' || view.port === undefined) return;
    const route = routeOf({ kind: 'active', port: view.port }, this.options.seasonSix);
    if (!route) return;
    const existing = this.lists.get(key);
    if (existing && existing.port === route.port && existing.status !== 'failed') return;
    if (existing?.status === 'failed' && existing.port === route.port) return; // Retry forgets a failed list
    const list: RealmList<S> = { port: route.port, status: 'loading', servers: [] };
    this.lists.set(key, list);
    void this.options.loadRealm(key, route).then((servers) => {
      if (this.disposed || this.lists.get(key) !== list) return;
      list.status = 'ok';
      list.servers = servers;
      this.notify();
      this.autoPick();
    }, () => {
      if (this.disposed || this.lists.get(key) !== list) return;
      list.status = 'failed';
      this.notify();
    });
  }
}
