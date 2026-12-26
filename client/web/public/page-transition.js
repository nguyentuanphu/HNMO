// Loaded first and blocking in every page which uses website-shell.css, so that it listens before the page is shown.
// The browser may skip the cross-fade between two pages, e.g. when the style sheet is late or the next page is opened
// too soon. That's no error: the page itself opens as usual.
(() => {
  for (const name of ['pageswap', 'pagereveal']) {
    window.addEventListener(name, (e) => {
      e.viewTransition?.ready.catch(() => {});
      e.viewTransition?.finished.catch(() => {});
    });
  }

  window.addEventListener('unhandledrejection', (e) => {
    // Skipped before the page could ask for it.
    if (e.reason?.name === 'InvalidStateError' && /ViewTransition/.test(e.reason.message)) e.preventDefault();
  });
})();
