const openers = [];

export function saveOpener() {
  const active = document.activeElement;
  openers.push(active instanceof HTMLElement ? active : null);
}

export function restoreOpener() {
  const opener = openers.pop();
  if (opener && opener.isConnected) {
    opener.focus();
  }
}
