// The (i) button: the HNMO guide (public/guide.html) over the game — what to play and what each
// feature does. An HNMO extra; the page loads on first open.

import { currentLanguage } from '../i18n.js';
import { syncOpenPanelState } from './rml.js';

export function toggleGuideOverlay(): void {
  const overlay = document.getElementById('guide');
  const frame = overlay?.querySelector('iframe');
  if (!overlay || !frame) return;
  const src = `guide.html?lang=${encodeURIComponent(currentLanguage())}`;
  if (frame.getAttribute('src') !== src) frame.setAttribute('src', src);
  overlay.hidden = !overlay.hidden;
  syncOpenPanelState();
}

export function setUpGuide(): void {
  const overlay = document.getElementById('guide');
  const frame = overlay?.querySelector('iframe');
  const close = overlay?.querySelector<HTMLButtonElement>('.close');
  if (!overlay || !frame || !close) return;
  const hide = () => { overlay.hidden = true; syncOpenPanelState(); };
  const toggle = () => toggleGuideOverlay();
  // The login screen links to it too.
  document.getElementById('loginGuide')?.addEventListener('click', (event) => { event.preventDefault(); toggle(); });
  close.addEventListener('click', hide);
  // HNMO's new-player guide panel (ui/onboardingWindow.ts) opens from here too, once the game runs.
  document.getElementById('guideOnboarding')?.addEventListener('click', () => {
    hide();
    window.dispatchEvent(new Event('hnmo-onboarding-open'));
  });
  // HNMO's event & boss timetable (ui/timetableWindow.ts) opens from (i) guide too.
  document.getElementById('guideTimetable')?.addEventListener('click', () => {
    hide();
    window.dispatchEvent(new Event('hnmo-timetable-open'));
  });
  overlay.addEventListener('click', (event) => { if (event.target === overlay) hide(); });
  window.addEventListener('keydown', (event) => { if (event.key === 'Escape' && !overlay.hidden) hide(); });
  // Keys pressed while the guide is open stay in the guide.
  overlay.addEventListener('pointerdown', (event) => event.stopPropagation());
}
