// Parts of the home page which the server can switch off as a whole, with every link to them.

/** Whether an answer of the server says that its part isn't shown on this server. Older servers don't say it. */
export function isPartShown(answer: { shown?: boolean } | null | undefined): boolean {
  return answer?.shown !== false;
}

/** Shows or hides a section and its links. An address which points to a hidden part leads to the start of the page. */
export function showPart(id: string, shown: boolean): void {
  const section = document.getElementById(id);
  if (section) section.hidden = !shown;
  for (const link of document.querySelectorAll<HTMLElement>(`a[href="#${id}"]`)) link.hidden = !shown;
  if (!shown && location.hash === `#${id}`) {
    history.replaceState(history.state, '', location.pathname + location.search);
    window.scrollTo(0, 0);
  }
}
