'use client';

import { useEffect } from 'react';
import { Loader2 } from 'lucide-react';
import { startImpersonation, type User } from '@/lib/auth';
import { IMPERSONATION_HANDOFF_PREFIX, safeImpersonationDestination } from '@/lib/impersonation';

/**
 * Handoff page for admin "Login as Customer".
 *
 * The admin page leaves the impersonation token in localStorage under a one-time
 * random key and opens this page with only that key in the URL fragment. Nothing in
 * the URL is trusted beyond looking that key up, so a link from outside the site
 * cannot supply a token, a user or a destination. We move the session into this tab's
 * sessionStorage, delete the one-time entry, then do a full page load of the
 * destination so the whole app boots with the customer's session instead of the admin's.
 */
export default function ImpersonatePage() {
  useEffect(() => {
    const hash = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : '';
    const nonce = new URLSearchParams(hash).get('n') ?? '';

    // Drop the key from this tab's history straight away
    window.history.replaceState(null, '', '/impersonate');

    let handoff: { token?: unknown; user?: unknown; expiresAt?: unknown; next?: unknown } | null = null;
    if (/^[0-9a-f-]{36}$/i.test(nonce)) {
      const key = IMPERSONATION_HANDOFF_PREFIX + nonce;
      const raw = localStorage.getItem(key);
      localStorage.removeItem(key);
      try {
        handoff = raw ? JSON.parse(raw) : null;
      } catch {
        handoff = null;
      }
    }

    const token = typeof handoff?.token === 'string' ? handoff.token : null;
    const user = handoff?.user && typeof handoff.user === 'object' ? (handoff.user as User) : null;

    // Nothing usable to hand off (stale bookmark, hand-edited URL) - go back to admin
    if (!token || !user) {
      window.location.replace('/admin');
      return;
    }

    startImpersonation(token, user, typeof handoff?.expiresAt === 'string' ? handoff.expiresAt : '');

    // Full page load so AuthProvider initialises from the impersonated session
    window.location.replace(safeImpersonationDestination(handoff?.next, window.location.origin));
  }, []);

  return (
    <div className="flex flex-col items-center justify-center py-24 text-foreground/70">
      <Loader2 className="h-8 w-8 animate-spin mb-4" />
      <p>Signing in as customer...</p>
    </div>
  );
}
