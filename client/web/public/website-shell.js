(() => {
  if (window.__hnmoWebsiteShellBound) return;
  window.__hnmoWebsiteShellBound = true;

  // The browser may skip the cross-fade between two pages, e.g. when the next one is opened too soon. That's no error.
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

  const prefetched = new Set();
  const reducedMotion = () => window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  function resolveInternalHtml(anchor) {
    if (!(anchor instanceof HTMLAnchorElement)) return null;
    if (anchor.target === '_blank' || anchor.hasAttribute('download')) return null;
    let url;
    try {
      url = new URL(anchor.href, window.location.href);
    } catch {
      return null;
    }
    if (url.origin !== window.location.origin) return null;
    if (!url.pathname.endsWith('.html')) return null;
    if (url.pathname === window.location.pathname && url.search === window.location.search && url.hash) return null;
    return url;
  }

  function prefetch(url) {
    if (!url) return;
    const key = url.pathname + url.search;
    if (prefetched.has(key)) return;
    prefetched.add(key);
    const link = document.createElement('link');
    link.rel = 'prefetch';
    link.as = 'document';
    link.href = key;
    document.head.appendChild(link);
  }

  const onHoverOrTouch = (e) => {
    const target = e.target;
    if (!(target instanceof Element)) return;
    const anchor = target.closest('a[href]');
    const url = resolveInternalHtml(anchor);
    if (url) prefetch(url);
  };

  document.addEventListener('pointerenter', onHoverOrTouch, true);
  document.addEventListener('touchstart', onHoverOrTouch, { capture: true, passive: true });

  let leavingNav = false;
  window.addEventListener('click', (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const target = e.target;
    if (!(target instanceof Element)) return;
    const anchor = target.closest('a[href]');
    const url = resolveInternalHtml(anchor);
    if (!url || 'CSSViewTransitionRule' in window || reducedMotion()) return;
    leavingNav = true;
  });

  window.addEventListener('beforeunload', () => {
    if (leavingNav && !('CSSViewTransitionRule' in window) && !reducedMotion()) {
      document.documentElement.classList.add('hn-leaving');
    }
    leavingNav = false;
  });

  window.addEventListener('pageshow', () => {
    leavingNav = false;
    document.documentElement.classList.remove('hn-leaving');
  });
})();
