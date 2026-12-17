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

function mountWebsiteCredit(): void {
  let footer = document.body.dataset.websitePage === 'game' ? document.querySelector('#login .panel') : document.querySelector('body > footer');
  if (!footer) { footer = document.createElement('footer'); document.body.append(footer); }
  const wrap = document.createElement('div');
  wrap.className = 'website-credit-wrap';
  const credit = document.createElement('small');
  credit.className = 'website-powered-by';
  const disclaimer = document.createElement('small');
  disclaimer.className = 'website-disclaimer';
  const translate = (): void => {
    const vi = document.documentElement.lang === 'vi';
    credit.textContent = vi ? 'Vận hành bởi HNMO, phát triển bởi HenryN' : 'Powered by HNMO, developed by HenryN';
    disclaimer.textContent = vi
      ? ' · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.'
      : ' · HNMO Developments only develops the software; this server is run by its host.';
  };
  new MutationObserver(translate).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
  translate(); wrap.append(credit, disclaimer); footer.append(wrap);
}

/** Scroll wide tables inside their card without replacing table nodes or event handlers. */
function mountScrollableTables(): void {
  if (document.body.dataset.websitePage === 'game') return;
  const wrap = (): void => {
    for (const table of document.querySelectorAll('table')) {
      if (table.closest('.website-table-scroll, .account-scroll, .safety-scroll, .preview-scroll')) continue;
      const scroll = document.createElement('div');
      scroll.className = 'website-table-scroll';
      table.before(scroll); scroll.append(table);
    }
  };
  wrap();
  new MutationObserver(wrap).observe(document.body, { childList: true, subtree: true });
}

void loadWebsiteSettings();
mountWebsiteNavigation();
mountWebsiteThemeLayout();
mountWebsiteCredit();
mountScrollableTables();
