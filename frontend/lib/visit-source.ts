// Where a visitor arrived from, for the admin Analytics page ("how many clicks from
// TikTok?"). The browser only gathers the clues; the server decides what they mean
// (TrafficSources.cs), counts one visit per visitor per source per day, and leaves out
// bots and admins.

import { getToken } from './auth';
import { getVisitorId } from './visitor-id';

const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5000/api';

/** Query parameters a link can use to say where it was posted, first match wins. */
const TAG_PARAMS = ['from', 'utm_source', 'ref', 'source'];

/** ?from= values the site's own links use (the messages page), which name no source. */
const INTERNAL_TAGS = ['admin', 'listing'];

/** Ids the platforms append to links themselves. */
const CLICK_ID_PARAMS = ['ttclid', 'fbclid', 'gclid'];

const SENT_KEY = 'lgs:visit-source-sent';
const LINKED_KEY = 'lgs:visitor-linked';

/**
 * Once signed in, tell the server this browser's earlier arrivals belong to the
 * account. Once per account per browser session. Fire-and-forget.
 */
export function linkVisitorToAccount(userId: string): void {
  const token = getToken();
  const visitorId = getVisitorId();
  if (!token || !visitorId) return;

  try {
    if (window.sessionStorage.getItem(LINKED_KEY) === userId) return;
    window.sessionStorage.setItem(LINKED_KEY, userId);
  } catch {
    // Storage blocked: getVisitorId would have returned null already.
  }

  fetch(`${API_BASE_URL}/visits/link`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: JSON.stringify({ visitorId }),
    keepalive: true,
  }).catch(() => {
    // Best-effort.
  });
}

export interface LandingClues {
  tag: string | null;
  /** Origin only: which site, never which page or what was in its address. */
  referrer: string | null;
  clickId: string | null;
}

export function landingClues(search: string, referrer: string, ownHost: string): LandingClues {
  const params = new URLSearchParams(search);

  let tag: string | null = null;
  for (const name of TAG_PARAMS) {
    const value = params.get(name)?.trim();
    if (value && !INTERNAL_TAGS.includes(value.toLowerCase())) {
      tag = value.slice(0, 60);
      break;
    }
  }

  const clickId = CLICK_ID_PARAMS.find((name) => params.has(name)) ?? null;

  let referrerOrigin: string | null = null;
  if (referrer) {
    try {
      const url = new URL(referrer);
      // android-app://com.instagram.android has no usable origin; keep scheme and host.
      if (url.host !== ownHost) referrerOrigin = `${url.protocol}//${url.host}/`;
    } catch {
      // An unreadable referrer is no clue at all.
    }
  }

  return { tag, referrer: referrerOrigin, clickId };
}

/**
 * Whether these clues are worth reporting. The first landing of a browser session always
 * is. After that only a link naming a different source is, so walking around the site,
 * reloading, or coming back from the payment page reports nothing.
 */
export function shouldReport(clues: LandingClues, alreadySent: string | null): boolean {
  if (alreadySent === null) return true;
  const named = clues.tag ?? clues.clickId;
  return named !== null && named !== alreadySent;
}

/** Report this landing if it is new. Fire-and-forget: never blocks or throws into the UI. */
export function recordVisitSource(): void {
  if (typeof window === 'undefined') return;

  let alreadySent: string | null = null;
  try {
    alreadySent = window.sessionStorage.getItem(SENT_KEY);
  } catch {
    // Storage blocked: report anyway; the server counts a visitor once a day per source.
  }

  const clues = landingClues(window.location.search, document.referrer, window.location.host);
  if (!shouldReport(clues, alreadySent)) return;

  try {
    window.sessionStorage.setItem(SENT_KEY, clues.tag ?? clues.clickId ?? '');
  } catch {
    // See above.
  }

  const token = getToken();
  fetch(`${API_BASE_URL}/visits`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify({ ...clues, visitorId: getVisitorId() }),
    keepalive: true,
  }).catch(() => {
    // Visit counting is best-effort; ignore failures.
  });
}
