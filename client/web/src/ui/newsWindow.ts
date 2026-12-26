// The news window (Shift+N), as on the desktop (news_window.rml): the host's posts in the frame of the game's own windows.
// It shows the public news of this season, or only the post of the login notice when the host doesn't publish them.

import { currentLanguage } from '../i18n.js';
import { currentSeason } from '../dataRoot.js';
import { appendSeasonToUrl } from '../launchSeason.js';
import { HnmoModalPanel } from './hnmoPanel.js';
import { newsNotice, pickLocalized, type PublicNewsFeed, type PublicNewsPost } from './newsPanel.js';

export class NewsWindow {
  private readonly panel = new HnmoModalPanel('hnmo-news-panel', '', () => this.render());
  private notice: PublicNewsPost | null = null;
  private posts: PublicNewsPost[] = [];

  constructor() {
    window.addEventListener('hnmo-news-open', () => this.open());
    this.render();
  }

  get isOpen(): boolean {
    return this.panel.isOpen;
  }

  open(): void {
    this.panel.open();
    this.render();
    void this.load();
  }

  close(): void {
    this.panel.close();
  }

  toggle(): void {
    if (this.isOpen) this.close();
    else this.open();
  }

  /** Keeps the post of the server's notice. */
  handle(bytes: Uint8Array): boolean {
    const notice = newsNotice(bytes);
    if (!notice?.latest?.id) return false;
    this.notice = notice.latest;
    if (this.isOpen) this.render();
    return true;
  }

  private async load(): Promise<void> {
    try {
      const response = await fetch(appendSeasonToUrl('/website/news', currentSeason()), { cache: 'no-store', signal: AbortSignal.timeout(5000) });
      if (!response.ok) return;
      const feed = (await response.json()) as PublicNewsFeed;
      this.posts = feed.enabled && Array.isArray(feed.posts) ? feed.posts : [];
      if (this.isOpen) this.render();
    } catch {
      /* The post of the notice stays. */
    }
  }

  private render(): void {
    const vi = currentLanguage() === 'vi';
    this.panel.setTitle(vi ? 'Tin tức & Thông báo (Shift+N)' : 'News & Notices (Shift+N)');
    const { notice } = this;
    const posts = notice && !this.posts.some(({ id }) => id === notice.id) ? [notice, ...this.posts] : this.posts;
    if (!posts.length) {
      const empty = document.createElement('div');
      empty.className = 'hnmo-muted';
      empty.textContent = vi ? 'Chưa có thông báo.' : 'No announcements.';
      this.panel.body.replaceChildren(empty);
      return;
    }
    this.panel.body.replaceChildren(...posts.map((post) => {
      const card = document.createElement('article');
      card.className = 'hnmo-card';
      const title = document.createElement('strong');
      title.textContent = pickLocalized(post.titleEn, post.titleVi);
      const text = document.createElement('div');
      text.style.whiteSpace = 'pre-line';
      text.style.overflowWrap = 'anywhere';
      text.textContent = pickLocalized(post.bodyEn, post.bodyVi);
      const when = document.createElement('div');
      when.className = 'hnmo-muted';
      when.textContent = [post.pinned ? (vi ? 'Ghim' : 'Pinned') : '', post.publishSydney ? `${post.publishSydney} Sydney` : ''].filter(Boolean).join(' · ');
      card.append(title, text);
      if (when.textContent) card.append(when);
      return card;
    }));
  }
}
