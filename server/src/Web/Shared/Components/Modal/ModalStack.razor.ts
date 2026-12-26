const openers: (HTMLElement | null)[] = [];

export function saveOpener(): void {
  const active = document.activeElement;
  openers.push(active instanceof HTMLElement ? active : null);
}

export function restoreOpener(): void {
  const opener = openers.pop();
  if (opener && opener.isConnected) {
    opener.focus();
  }
}

export function hasOpenListOrPicker(): boolean {
  const modal = document.querySelector('.modal.show:last-of-type') ?? document.querySelector('.modal.show');
  if (modal && modal.querySelector('.typeahead-results, [role="listbox"], .dropdown-menu.show')) {
    return true;
  }

  const active = document.activeElement;
  if (active instanceof HTMLSelectElement) {
    return true;
  }

  if (active instanceof HTMLInputElement && (active.type === 'date' || active.type === 'datetime-local' || active.type === 'time')) {
    return true;
  }

  return false;
}
