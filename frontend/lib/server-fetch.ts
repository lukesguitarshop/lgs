/**
 * Cached server-side reads of the shop's API.
 *
 * Public pages are built once and served from Vercel's cache until they expire, so a
 * page view costs no server time. The shortest lifetime among a page's reads decides how
 * long the page itself is kept. That makes failures matter more than they used to: an
 * empty list swallowed here would be published as "nothing in stock" for the whole
 * window. So a failed read throws, and Next keeps serving the last good copy instead.
 */

/** Pages showing what is for sale right now. */
export const LIVE_TTL = 300;
/** Browsing and search-engine pages: makers, models, price guides, the sold archive. */
export const CATALOG_TTL = 3600;
/** A sold guitar's own page, which has no reason to change. */
export const SOLD_LISTING_TTL = 86400;

export function serverApiBaseUrl(): string {
  return process.env.NEXT_PUBLIC_API_BASE_URL || 'https://guitar-price-api.fly.dev/api';
}

/** The cache tag on one guitar's page, so an admin edit can refresh just that page. */
export function listingTag(id: string): string {
  return `listing-${id.toLowerCase()}`;
}

interface ReadOptions {
  revalidate: number;
  tags?: string[];
}

/** The parsed answer, or null for "no such thing" (404) and "nothing set" (204). */
export async function readApi<T>(path: string, next: ReadOptions): Promise<T | null> {
  const res = await fetch(`${serverApiBaseUrl()}${path}`, { next });
  if (res.status === 404 || res.status === 204) return null;
  if (!res.ok) throw new Error(`API: ${path} answered ${res.status}`);
  return (await res.json()) as T;
}

/**
 * A list. Throws when the API is down, except while the site is being built: a deploy
 * should not fail because the API is restarting, and the page corrects itself at its
 * first refresh.
 */
export async function readApiList<T>(path: string, next: ReadOptions): Promise<T[]> {
  try {
    return (await readApi<T[]>(path, next)) ?? [];
  } catch (error) {
    if (process.env.NEXT_PHASE !== 'phase-production-build') throw error;
    console.error(`Build: could not read ${path}, continuing without it:`, error);
    return [];
  }
}
