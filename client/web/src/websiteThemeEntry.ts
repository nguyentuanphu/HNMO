import { mountWebsiteThemeLayout } from './websiteThemeLayout.js';
import { loadWebsiteSettings } from './websiteTheme.js';

/** Wraps the existing links without replacing their elements, destinations or handlers. */
function mountWebsiteNavigation(): void {
  if (document.body.dataset.websitePage !== 'home') return;
  const nav = document.querySelector<HTMLElement>('body > header > nav');
  if (!nav) return;
  const menu = document.createElement('details');
  menu.className = 'website-navigation';
  const toggle = document.createElement('summary');
  const translate = (): void => {
    const vi = document.documentElement.lang === 'vi';
    toggle.textContent = vi ? 'Menu website' : 'Website menu';
    toggle.title = vi ? 'Mở hoặc đóng menu; mọi mục trên website vẫn có ở đây.' : 'Open or close navigation; every website section remains here.';
  };
  nav.before(menu); menu.append(toggle, nav);
  const mobile = matchMedia('(max-width: 850px)');
  const resize = (): void => { menu.open = !mobile.matches; };
  mobile.addEventListener('change', resize);
  new MutationObserver(translate).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
  translate(); resize();
}

const CREDIT_EN = 'Powered by HNMO, developed by HenryN';
const CREDIT_VI = 'Vận hành bởi HNMO, phát triển bởi HenryN';
const CREDIT_INLINE_STYLE = 'display:block;visibility:visible;opacity:1;margin:10px auto 0;padding:4px 10px;font:500 12px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif;text-align:center;color:#eef1f7;background:rgba(12,16,24,0.88);border:1px solid rgba(212,166,74,0.35);border-radius:6px;box-sizing:border-box;max-width:100%;';

function applyCreditProtection(credit: HTMLElement): void {
  credit.id = 'hnmo-dev-credit';
  credit.className = 'hnmo-dev-credit website-powered-by';
  credit.style.cssText = CREDIT_INLINE_STYLE;
  credit.style.setProperty('opacity', '1', 'important');
  credit.style.setProperty('color', '#eef1f7', 'important');
  credit.style.setProperty('background', 'rgba(12,16,24,0.88)', 'important');
}

export function mountWebsiteCredit(): void {
  let footer = document.body.dataset.websitePage === 'game' ? document.querySelector('#login .panel') : document.querySelector('body > footer');
  if (!footer) { footer = document.createElement('footer'); document.body.append(footer); }
  let credit = footer.querySelector<HTMLElement>('#hnmo-dev-credit') ?? document.getElementById('hnmo-dev-credit');
  if (!credit) {
    credit = document.createElement('small');
    footer.append(credit);
  } else if (footer.querySelector('#hnmo-dev-credit') !== credit) {
    footer.append(credit);
  }
  applyCreditProtection(credit);
  const translate = (): void => {
    credit.textContent = document.documentElement.lang === 'vi' ? CREDIT_VI : CREDIT_EN;
  };
  new MutationObserver(translate).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
  translate();
}

/** Scroll wide tables inside their card without replacing table nodes or event handlers. */
function mountScrollableTables(): void {
  if (document.body.dataset.websitePage === 'game') return;
  const wrap = (): void => {
    for (const table of document.querySelectorAll('table')) {
      if (table.closest('.website-table-scroll, .account-scroll, .safety-scroll, .preview-scroll')) continue;
      const scroll = document.createElement('div');
      scroll.className = 'website-table-scroll';
      scroll.tabIndex = 0;
      scroll.setAttribute('role', 'region');
      table.before(scroll); scroll.append(table);
    }
  };
  wrap();
  new MutationObserver(wrap).observe(document.body, { childList: true, subtree: true });
}

if (typeof document !== 'undefined') {
  void loadWebsiteSettings();
  mountWebsiteNavigation();
  mountWebsiteThemeLayout();
  mountWebsiteCredit();
  mountScrollableTables();
}
