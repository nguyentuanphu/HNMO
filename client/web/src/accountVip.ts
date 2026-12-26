import type { VipCoinType, VipOfferView, VipOperation, VipStateView } from './vipModels.js';
import { getHostTimeZone } from './hostTimeZone.js';
import { vipText, type VipTextKey } from './vipTexts.js';

export interface VipRealmOption {
  id: string;
  labelEn: string;
  labelVi: string;
}

interface Options {
  language(): 'en' | 'vi';
  accountKey(): string;
  realm?(): string | null | undefined;
  request<T>(path: string, body?: Readonly<Record<string, unknown>>): Promise<T>;
  changed(): void;
  error(error: unknown): void;
  realms?: readonly VipRealmOption[];
  selectedRealm?: () => string;
  onSelectRealm?: (realm: string) => void;
}

/** Uses the dashboard's authenticated request helper; stores no password or login ticket. */
export class AccountVip {
  readonly root = document.createElement('div');
  private state: VipStateView | null = null;
  private selected: VipOfferView | null = null;
  private operation: VipOperation | null = null;
  private busy = false;
  private authenticated = false;
  private helpOpen = false;
  private realmErrorState: { key: 'unknownRealm' | 'realmBridgeUnavailable'; arg: string } | null = null;
  private loadedRealm: string | null = null;
  private generation = 0;

  constructor(private readonly options: Options) { this.root.id = 'accountVip'; }

  async open(): Promise<void> {
    this.authenticated = true;
    await this.read();
  }

  reset(): void {
    this.generation++; this.authenticated = false; this.state = null;
    this.selected = null; this.operation = null; this.busy = false; this.realmErrorState = null; this.loadedRealm = null;
    this.root.hidden = true; this.root.replaceChildren();
  }

  refreshLanguage(authenticated: boolean): void {
    this.authenticated = authenticated;
    this.render();
  }

  private t(key: VipTextKey, ...values: readonly (string | number)[]): string { return vipText(this.options.language(), key, ...values); }

  private node<K extends keyof HTMLElementTagNameMap>(tag: K, text = ''): HTMLElementTagNameMap[K] {
    const node = document.createElement(tag); node.textContent = text; return node;
  }

  private button(label: VipTextKey, hint: VipTextKey, action: () => void): HTMLButtonElement {
    const button = this.node('button', this.t(label)); button.type = 'button'; button.className = 'hnmo-btn';
    button.title = this.t(hint); button.disabled = this.busy;
    button.addEventListener('click', () => { if (!button.disabled && (!this.busy || label === 'help')) action(); }); return button;
  }

  private coin(coin: VipCoinType): string { return this.t(coin === 'WCoinC' ? 'wCoinC' : coin === 'WCoinP' ? 'wCoinP' : 'goblin'); }
  private name(value: { nameEn: string; nameVi: string }): string { return this.options.language() === 'vi' ? value.nameVi : value.nameEn; }

  private date(utc: string): string {
    const date = new Date(utc);
    if (!Number.isFinite(date.getTime())) return this.t('unknownDate');
    return new Intl.DateTimeFormat(this.options.language() === 'vi' ? 'vi-VN' : 'en-AU', {
      timeZone: getHostTimeZone(), year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
    }).format(date);
  }

  private storageRealmKey(): string {
    return (this.options.selectedRealm?.() ?? this.options.realm?.() ?? this.state?.realm ?? 's6').trim().toLowerCase() || 's6';
  }

  private realmId(): string {
    return this.storageRealmKey();
  }

  private endpoint(action: 'state' | 'purchase' | 'daily'): string {
    const realm = this.realmId();
    const base = `/portal/account/vip/${action}`;
    return realm !== 's6' ? `${base}?season=${encodeURIComponent(realm)}` : base;
  }

  private operationKey(account: string): string {
    const realm = this.realmId();
    return realm !== 's6'
      ? `hnmo.vip.operation.${realm}.${account}`
      : `hnmo.vip.operation.${account}`;
  }

  private remember(operation: VipOperation | null): void {
    this.operation = operation;
    const account = this.options.accountKey().trim().toUpperCase();
    if (!account) return;
    try {
      const key = this.operationKey(account);
      if (operation) sessionStorage.setItem(key, JSON.stringify(operation));
      else sessionStorage.removeItem(key);
    } catch { /* Recovery also reads the account-bound pending intent from the server. */ }
  }

  private savedOperation(): VipOperation | null {
    try {
      const account = this.options.accountKey().trim().toUpperCase();
      if (!account) return null;
      const raw: unknown = JSON.parse(sessionStorage.getItem(this.operationKey(account)) ?? 'null');
      if (!raw || typeof raw !== 'object' || !('operationId' in raw) || !('levelId' in raw) || !('days' in raw) || !('offerToken' in raw)) return null;
      if (typeof raw.operationId !== 'string' || !/^[a-f0-9-]{36}$/i.test(raw.operationId) || typeof raw.levelId !== 'number' || !Number.isSafeInteger(raw.levelId)
        || typeof raw.days !== 'number' || !Number.isSafeInteger(raw.days) || typeof raw.offerToken !== 'string' || !/^[a-f0-9]{64}$/i.test(raw.offerToken)) return null;
      const opRealm = 'realm' in raw && typeof raw.realm === 'string' && raw.realm.trim() ? raw.realm.trim() : undefined;
      if (opRealm && opRealm.toLowerCase() !== this.storageRealmKey()) return null;
      return opRealm
        ? { operationId: raw.operationId, levelId: raw.levelId, days: raw.days, offerToken: raw.offerToken, realm: opRealm }
        : { operationId: raw.operationId, levelId: raw.levelId, days: raw.days, offerToken: raw.offerToken };
    } catch { return null; }
  }

  private async read(): Promise<void> {
    const generation = ++this.generation;
    const realm = this.realmId();
    if (this.loadedRealm !== realm) {
      this.state = null;
      this.selected = null;
      this.operation = null;
      this.loadedRealm = realm;
    }
    const knownRealm = this.options.realms?.find(r => r.id === realm);
    if (this.options.realms?.length && !knownRealm) {
      this.state = null;
      this.selected = null;
      this.operation = null;
      this.loadedRealm = realm;
      this.realmErrorState = { key: 'unknownRealm', arg: realm };
      this.busy = false;
      this.render();
      return;
    }
    this.busy = true; this.realmErrorState = null; this.render();
    try {
      const saved = this.savedOperation();
      const body: Record<string, unknown> = saved ? { operationId: saved.operationId } : {};
      const hintRealm = this.state?.realm ?? saved?.realm;
      if (hintRealm) body.realm = hintRealm;
      const state = await this.options.request<VipStateView>(this.endpoint('state'), body);
      if (generation !== this.generation || !this.authenticated) return;
      this.state = state; this.selected = null; this.remember(state.pending ?? (state.status === 'Pending' ? saved : null));
    } catch (error: unknown) {
      if (generation === this.generation && this.authenticated) {
        this.state = null;
        this.selected = null;
        this.operation = null;
        const found = this.options.realms?.find(r => r.id === realm);
        const key = error && typeof error === 'object' && 'key' in error ? (error as { key?: unknown }).key : undefined;
        if (found && realm !== 's6' && key !== 'loginError' && key !== 'rateError') {
          this.realmErrorState = { key: 'realmBridgeUnavailable', arg: realm };
        } else {
          this.options.error(error);
        }
      }
    } finally {
      if (generation === this.generation) { this.busy = false; this.render(); }
    }
  }

  private async purchase(): Promise<void> {
    if (this.busy || !this.operation) return;
    const operation = this.operation; const generation = ++this.generation;
    this.busy = true; this.render();
    try {
      const targetRealm = operation.realm ?? this.state?.realm;
      const payload = targetRealm ? { ...operation, realm: targetRealm } : { ...operation };
      const state = await this.options.request<VipStateView>(this.endpoint('purchase'), payload);
      if (generation !== this.generation || !this.authenticated) return;
      this.state = state; this.selected = null;
      this.remember(state.pending ?? (state.status === 'Pending' ? operation : null));
      if (state.status === 'Applied') this.options.changed();
    } catch (error: unknown) {
      if (generation === this.generation && this.authenticated) this.options.error(error);
    } finally {
      if (generation === this.generation) { this.busy = false; this.render(); }
    }
  }

  private async claimDaily(): Promise<void> {
    if (this.busy || !this.state?.daily.available) return;
    const generation = ++this.generation; this.busy = true; this.render();
    try {
      const realm = (this.options.realms?.length ? this.realmId() : undefined) ?? this.state.realm;
      const state = await this.options.request<VipStateView>(
        this.endpoint('daily'),
        this.state.realm ? { realm: this.state.realm } : undefined);
      if (generation !== this.generation || !this.authenticated) return;
      this.state = state;
      if (state.status === 'DailyApplied' || state.status === 'AlreadyClaimed') this.options.changed();
    } catch (error: unknown) {
      if (generation === this.generation && this.authenticated) this.options.error(error);
    } finally {
      if (generation === this.generation) { this.busy = false; this.render(); }
    }
  }

  private status(): string {
    const status = this.state?.status;
    if (status === 'Applied') return this.t('applied');
    if (status === 'DailyApplied') return this.t('dailyApplied');
    if (status === 'AlreadyClaimed') return this.t('claimed');
    if (status === 'DailyPending') return this.t('dailyPending');
    if (status === 'DailyUnavailable') return this.t('dailyUnavailable');
    if (status === 'BalanceFull') return this.t('balanceFull');
    if (status === 'Pending' || this.operation) return this.t('pending');
    if (status === 'Online') return this.t('online');
    if (status === 'PriceChanged') return this.t('changed');
    if (status === 'Conflict') return this.t('conflict');
    const keys: Readonly<Record<string, VipTextKey>> = { Disabled: 'off', InsufficientCoins: 'insufficient', DifferentActiveLevel: 'different', Invalid: 'invalid', UnknownLevel: 'invalid', UnknownDuration: 'invalid' };
    if (status === 'Refused') return this.t(keys[this.state?.rule ?? ''] ?? 'invalid');
    return '';
  }

  private realmErrorText(): string | null {
    if (!this.realmErrorState) return null;
    if (this.realmErrorState.key === 'unknownRealm') {
      return this.t('unknownRealm', this.realmErrorState.arg);
    }
    const found = this.options.realms?.find(r => r.id === this.realmErrorState?.arg);
    const label = found ? (this.options.language() === 'vi' ? found.labelVi : found.labelEn) : this.realmErrorState.arg;
    return this.t('realmBridgeUnavailable', label);
  }

  private benefits(value: { experiencePercent: number; zenPercent: number; dailyCoins: number; dailyCoinType: VipCoinType }): HTMLElement {
    const result = this.node('ul');
    result.append(this.node('li', this.t('experience', value.experiencePercent)), this.node('li', this.t('zen', value.zenPercent)));
    if (value.dailyCoins > 0) result.append(this.node('li', this.t('daily', value.dailyCoins, this.coin(value.dailyCoinType))));
    return result;
  }

  private render(): void {
    this.root.hidden = !this.authenticated;
    if (!this.authenticated) { this.root.replaceChildren(); return; }
    this.root.replaceChildren(this.node('h3', this.t('title')));
    if (this.options.realms?.length) {
      const bar = this.node('div');
      bar.className = 'vip-realms';
      bar.id = 'accountVipRealms';
      bar.setAttribute('role', 'group');
      bar.setAttribute('aria-label', this.t('realmLabel'));
      bar.style.display = 'flex';
      bar.style.flexWrap = 'wrap';
      bar.style.gap = '6px';
      bar.style.alignItems = 'center';
      bar.style.marginBottom = '8px';
      const label = this.node('span', `${this.t('realmLabel')}:`);
      label.style.fontWeight = '600';
      bar.append(label);
      const current = this.realmId();
      for (const r of this.options.realms) {
        const b = this.node('button', this.options.language() === 'vi' ? r.labelVi : r.labelEn);
        b.type = 'button';
        b.dataset.vipRealm = r.id;
        b.setAttribute('aria-pressed', String(r.id === current));
        b.title = this.t('realmLabel');
        b.disabled = this.busy;
        b.addEventListener('click', () => {
          if (this.busy || r.id === this.realmId()) return;
          this.selected = null;
          this.operation = null;
          this.state = null;
          this.options.onSelectRealm?.(r.id);
        });
        bar.append(b);
      }
      const note = this.node('p', this.t('realmNote'));
      note.className = 'vip-realm-note';
      note.style.marginTop = '0';
      this.root.append(bar, note);
    }
    const help = this.button('help', 'helpHint', () => { this.helpOpen = !this.helpOpen; this.render(); });
    help.disabled = false; help.setAttribute('aria-expanded', String(this.helpOpen)); help.setAttribute('aria-controls', 'accountVipHelp');
    const explanation = this.node('p', this.t('helpBody')); explanation.id = 'accountVipHelp'; explanation.hidden = !this.helpOpen;
    this.root.append(help, explanation, this.button('refresh', 'refreshHint', () => { void this.read(); }));
    const status = this.node('p', this.busy ? this.t('loading') : this.status()); status.setAttribute('role', 'status');
    if (!this.busy && this.state?.status === 'Refused' && this.state.rule === 'InsufficientCoins') {
      const link = document.createElement('a');
      link.href = 'topup.html';
      link.target = '_blank';
      link.rel = 'noopener';
      link.textContent = this.options.language() === 'vi' ? ' Nạp coin →' : ' Top up →';
      status.append(link);
    }
    this.root.append(status);
    if (!this.state) { if (!this.busy) status.textContent = this.realmErrorText() ?? this.t('unavailable'); return; }
    if (!this.state.enabled) this.root.append(this.node('p', this.t('off')));
    if (this.state.active) {
      const active = this.state.active;
      this.root.append(this.node('h4', this.name(active)), this.node('p', this.t('until', this.date(active.untilUtc))), this.benefits(active));
      if (active.dailyCoins > 0) {
        this.root.append(this.node('p', this.t('dailyNote')));
        const claim = this.button('claim', 'claimHint', () => { void this.claimDaily(); });
        claim.disabled ||= !this.state.daily.available; this.root.append(claim);
        if (this.state.daily.claimed) this.root.append(this.node('p', this.t('claimed')));
      }
    } else if ((this.state.legacyLevel ?? 0) > 0) this.root.append(this.node('p', this.t('legacy')));
    else if (!this.operation) this.root.append(this.node('p', this.t('none')));
    if (this.operation) {
      this.root.append(this.button('retry', 'retryHint', () => { void this.purchase(); })); return;
    }
    if (this.selected) {
      const offer = this.selected;
      this.root.append(this.node('p', this.t('review', this.name(offer), offer.days, offer.price, this.coin(offer.coinType))));
      this.root.append(this.button('confirm', 'confirmHint', () => {
        const op: VipOperation = this.state?.realm
          ? { operationId: crypto.randomUUID(), levelId: offer.levelId, days: offer.days, offerToken: offer.offerToken, realm: this.state.realm }
          : { operationId: crypto.randomUUID(), levelId: offer.levelId, days: offer.days, offerToken: offer.offerToken };
        this.remember(op);
        void this.purchase();
      }), this.button('cancel', 'cancelHint', () => { this.selected = null; this.render(); })); return;
    }
    if (!this.state.enabled) return;
    this.root.append(this.node('h4', this.t('offers')));
    for (const offer of this.state.offers) {
      const card = this.node('div'); card.className = 'account-card';
      card.append(this.node('h4', this.name(offer)), this.node('p', this.t('days', offer.days)), this.node('p', this.t('price', offer.price, this.coin(offer.coinType))), this.benefits(offer));
      const review = this.button('choose', 'chooseHint', () => { this.selected = offer; this.render(); });
      review.disabled ||= this.state.active !== null && this.state.active.levelId !== offer.levelId;
      card.append(review); this.root.append(card);
    }
  }
}
