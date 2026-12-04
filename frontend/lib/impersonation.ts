// Shared launcher for admin "Login as Customer", used from both the user list
// and the user detail page.

import { impersonateUser } from './api';

/** localStorage key prefix for a pending handoff; the suffix is a one-time random id. */
export const IMPERSONATION_HANDOFF_PREFIX = 'impersonation_handoff_';

/**
 * Where an impersonated tab may land: a path on this site and nothing else. Anything
 * that could leave the site or run script (another origin, "//host", "javascript:")
 * falls back to the profile page.
 */
export function safeImpersonationDestination(next: unknown, origin: string): string {
  const fallback = '/profile';
  if (typeof next !== 'string' || !next.startsWith('/') || next.startsWith('//') || next.includes(String.fromCharCode(92))) {
    return fallback;
  }
  try {
    const url = new URL(next, origin);
    return url.origin === origin ? url.pathname + url.search + url.hash : fallback;
  } catch {
    return fallback;
  }
}

/**
 * Opens a new tab signed in as the given customer.
 *
 * The tab is opened synchronously so the browser does not treat it as a popup,
 * then pointed at the handoff page once the token comes back. The token is left in
 * localStorage under a one-time random key and only that key travels in the URL, so
 * the handoff page can only ever be fed by a tab on this site: a link from anywhere
 * else has no way to plant a session or a destination.
 *
 * @param next Where the impersonated tab should land. Guests have no profile
 *   page to land on, so callers should send them somewhere they can actually use.
 * @throws when the token could not be issued; the opened tab is closed first.
 */
export async function openImpersonationTab(userId: string, next?: string): Promise<void> {
  const tab = window.open('about:blank', '_blank');
  try {
    const res = await impersonateUser(userId);
    const nonce = crypto.randomUUID();
    localStorage.setItem(
      IMPERSONATION_HANDOFF_PREFIX + nonce,
      JSON.stringify({ token: res.token, expiresAt: res.expiresAt, user: res.user, next })
    );

    const url = `/impersonate#n=${nonce}`;
    if (tab) {
      tab.location.href = url;
    } else {
      window.open(url, '_blank');
    }
  } catch (err) {
    tab?.close();
    throw err;
  }
}

/**
 * Turns an API rejection into something worth showing next to the button.
 */
export function impersonationErrorMessage(err: unknown): string {
  if (err && typeof err === 'object' && 'message' in err) {
    return String((err as { message: unknown }).message);
  }
  return 'Failed to start session';
}
