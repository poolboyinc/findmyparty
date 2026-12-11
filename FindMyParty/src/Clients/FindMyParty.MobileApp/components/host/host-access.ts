// Who may see which part of the host area. Pure (no React Native), tested in services/__tests__/hostAccess.test.mjs.

/**
 * - `host`: a Host or an Admin, everything.
 * - `door`: a door login, the scanner only.
 * - `guest`: signed in, but not for the host area.
 * - `none`: no session.
 */
export type HostAccess = 'host' | 'door' | 'guest' | 'none';

export function hostAccessOf(roles: readonly string[] | null | undefined): HostAccess {
  if (!roles) return 'none';
  if (roles.includes('Host') || roles.includes('Admin')) return 'host';
  if (roles.includes('Door')) return 'door';
  return 'guest';
}

/**
 * What the host area does for this access on this screen (`segments` from expo-router, e.g.
 * `['admin', '(tabs)', 'scan']`): show it, or send the user elsewhere. The sign-in screen is always shown.
 */
export function hostRouteDecision(
  access: HostAccess,
  segments: readonly string[],
): 'show' | 'to-sign-in' | 'to-scanner' | 'not-for-guests' {
  if (segments[1] === 'login') return 'show';
  if (access === 'host') return 'show';
  if (access === 'door') return segments[segments.length - 1] === 'scan' ? 'show' : 'to-scanner';
  if (access === 'guest') return 'not-for-guests';
  return 'to-sign-in';
}
