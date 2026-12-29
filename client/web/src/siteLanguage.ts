// Language controls shared by the public account page and the in-game guide frame.
import { gameName, loadGameName, showCommunityLinks } from './gameName.js';
import { currentLanguage, onLanguageChange, savedLanguage, setLanguage, translate } from './i18n.js';

const PICKERS = '[data-site-language], [data-play-lang], [data-gift-lang], [data-reset-lang], [data-safety-lang]';
const STORAGE_KEY = 'hnmo.language';
let synchronizing = false;
const queryLang = typeof location !== 'undefined' ? new URLSearchParams(location.search).get('lang') : null;
/** The visitor's choice: query override, else saved one at the start, then each language whose texts could be loaded. */
let chosen = queryLang === 'en' || queryLang === 'vi' ? queryLang : savedLanguage();

function buttonLanguage(button: HTMLElement): string | undefined {
  return button.dataset.siteLanguage ?? button.dataset.playLang ?? button.dataset.giftLang ?? button.dataset.resetLang ?? button.dataset.safetyLang;
}

function updateLabels(): void {
  const language = currentLanguage();
  for (const button of document.querySelectorAll<HTMLElement>('[data-site-language]')) {
    button.setAttribute('aria-pressed', String(buttonLanguage(button) === language));
  }
  const label = document.body.dataset.pageLabel ?? '';
  document.title = label ? `${gameName()} · ${translate(label) ?? label}` : gameName();
}

/** The account sections keep their own language, and their pickers save it. */
function clickSectionPickers(language: string): void {
  for (const button of document.querySelectorAll<HTMLButtonElement>(PICKERS)) {
    if (!button.dataset.siteLanguage && buttonLanguage(button) === language) button.click();
  }
}

async function chooseLanguage(language: string): Promise<void> {
  if (synchronizing) return;
  synchronizing = true;
  try {
    clickSectionPickers(language); // before translating the rest
    await setLanguage(language);
    chosen = language;
  } catch {
    // The translation file is unavailable: the whole page stays in the language it has, the sections included,
    // and the saved choice stays as it was (the next visit tries it again).
    clickSectionPickers(currentLanguage());
    try { localStorage.setItem(STORAGE_KEY, chosen); } catch { /* Storage is optional. */ }
    updateLabels();
  } finally {
    synchronizing = false;
  }
}

document.addEventListener('click', (event) => {
  const button = event.target instanceof Element ? event.target.closest<HTMLElement>(PICKERS) : null;
  const language = button && buttonLanguage(button);
  if (!synchronizing && (language === 'en' || language === 'vi')) void chooseLanguage(language);
});

onLanguageChange(updateLabels);
void loadGameName().then(() => { showCommunityLinks(); updateLabels(); });
void chooseLanguage(chosen);
