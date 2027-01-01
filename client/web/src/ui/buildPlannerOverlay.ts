import { currentLanguage } from '../i18n.js';
import { syncOpenPanelState } from './rml.js';
import { mountBuildPlanner, type BuildPlannerHandle } from './buildPlannerPanel.js';

let handle: BuildPlannerHandle | null = null;

function ensureMounted(host: HTMLElement): void {
  const locale = currentLanguage() === 'vi' ? 'vi' : 'en';
  if (!handle) {
    handle = mountBuildPlanner(host, { initialLocale: locale });
  } else {
    handle.setLocale(locale);
  }
}

export function toggleBuildPlannerOverlay(): void {
  const overlay = document.getElementById('plannerOverlay');
  const host = document.getElementById('plannerModalHost');
  if (!overlay || !host) return;
  if (overlay.hidden) {
    ensureMounted(host);
    overlay.hidden = false;
  } else {
    overlay.hidden = true;
  }
  syncOpenPanelState();
}

export function setUpBuildPlannerOverlay(): void {
  const overlay = document.getElementById('plannerOverlay');
  const host = document.getElementById('plannerModalHost');
  const close = overlay?.querySelector<HTMLButtonElement>('.close');
  if (!overlay || !host || !close) return;

  const hide = () => {
    overlay.hidden = true;
    syncOpenPanelState();
  };

  document.getElementById('loginPlanner')?.addEventListener('click', (event) => {
    event.preventDefault();
    toggleBuildPlannerOverlay();
  });

  window.addEventListener('hnmo-build-planner-open', () => {
    ensureMounted(host);
    overlay.hidden = false;
    syncOpenPanelState();
  });

  close.addEventListener('click', hide);
  overlay.addEventListener('click', (event) => {
    if (event.target === overlay) hide();
  });
  window.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !overlay.hidden) hide();
  });
  overlay.addEventListener('pointerdown', (event) => event.stopPropagation());
}
