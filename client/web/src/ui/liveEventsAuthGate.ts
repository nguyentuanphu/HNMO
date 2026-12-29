// LiveEvents RequireAuthenticatedViewer gate helper (zero dependencies, strict TypeScript).

export interface LiveEventsViewerPolicy {
  requireAuthenticatedViewer: boolean;
}

export interface ViewerAccessDecision {
  allowed: boolean;
  reason: 'auth-required' | null;
}

export const DEFAULT_LIVE_EVENTS_VIEWER_POLICY: Readonly<LiveEventsViewerPolicy> = {
  requireAuthenticatedViewer: true,
};

export const LIVE_EVENTS_AUTH_LABELS = {
  en: {
    gateTitle: 'Sign in to watch live events',
    requireAuthToggle: 'Require signed-in viewer',
  },
  vi: {
    gateTitle: 'Đăng nhập để xem sự kiện trực tiếp',
    requireAuthToggle: 'Yêu cầu người xem đăng nhập',
  },
} as const;

export function evaluateViewerAccess(
  policy: LiveEventsViewerPolicy | undefined,
  isAuthenticated: boolean,
): ViewerAccessDecision {
  const requireAuth = policy?.requireAuthenticatedViewer ?? DEFAULT_LIVE_EVENTS_VIEWER_POLICY.requireAuthenticatedViewer;
  if (requireAuth && !isAuthenticated) {
    return { allowed: false, reason: 'auth-required' };
  }
  return { allowed: true, reason: null };
}
