import { NextResponse, type NextRequest } from 'next/server';
import { listingPath } from '@/lib/seo';

/**
 * Sends bare "/listing/<id>" addresses (emails, old shared links) to the guitar's current
 * "/listing/<title-words>-<id>" one, keeping the query string so a link's ?from=tiktok
 * still says where the visitor came from.
 *
 * The listing page makes the same redirect, and answers 404 for guitars that do not
 * exist, but it is cached per path and so cannot carry the query across. Everything
 * except a whole-page request for a bare id skips this file: it runs on every request it
 * matches, cached page or not, and each run is billed.
 */
export async function proxy(request: NextRequest) {
  const id = request.nextUrl.pathname.slice('/listing/'.length);
  const apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL || 'https://guitar-price-api.fly.dev/api';
  try {
    const res = await fetch(`${apiBaseUrl}/listings/${id}`, {
      signal: AbortSignal.timeout(4000),
    });
    if (!res.ok) return NextResponse.next();

    const listing: { id?: string; listing_title?: string } = await res.json();
    if (!listing.id || !listing.listing_title) return NextResponse.next();

    const url = request.nextUrl.clone();
    url.pathname = listingPath(listing.id, listing.listing_title);
    if (url.pathname === request.nextUrl.pathname) return NextResponse.next();
    return NextResponse.redirect(url, 308);
  } catch {
    return NextResponse.next();
  }
}

export const config = {
  matcher: [
    {
      source: '/listing/:id([0-9a-fA-F]{24})',
      missing: [
        { type: 'header', key: 'rsc' },
        { type: 'header', key: 'next-router-prefetch' },
      ],
    },
  ],
};
