/**
 * Buyer reviews, read server-side so a sold guitar's page can show what its buyer said
 * and, for reviews written on this site, tell search engines about it.
 */

import { SOLD_LISTING_TTL, serverApiBaseUrl } from './server-fetch';

export interface ShopReview {
  id: string;
  guitar_name: string | null;
  reviewer_name: string | null;
  review_date: string;
  rating: number;
  review_text: string | null;
  /** "site" for reviews written on lukesguitarshop.com, "reverb" for ones brought over. */
  source?: string | null;
}

interface ReviewsPage {
  reviews: ShopReview[];
  total_pages: number;
}

/** The API hands out at most this many a page. */
const PAGE_SIZE = 100;
/** A ceiling on the loop, in case the API ever misreports its page count. */
const MAX_PAGES = 20;

/**
 * Every review. Kept as long as the sold guitar's page that shows them, since a shorter
 * lifetime here would shorten that page's too. Empty when the API is down, so pages still render.
 */
export async function getAllReviews(): Promise<ShopReview[]> {
  const all: ShopReview[] = [];
  try {
    for (let page = 1; page <= MAX_PAGES; page++) {
      const res = await fetch(`${serverApiBaseUrl()}/reviews?pageSize=${PAGE_SIZE}&page=${page}`, {
        next: { revalidate: SOLD_LISTING_TTL },
      });
      if (!res.ok) {
        console.error('Reviews: API answered', res.status);
        break;
      }
      const body = (await res.json()) as ReviewsPage;
      all.push(...body.reviews);
      if (page >= body.total_pages) break;
    }
  } catch (error) {
    console.error('Reviews: could not fetch:', error);
  }
  return all;
}

function sameTitle(a: string | null | undefined, b: string): boolean {
  return (a ?? '').trim().toLowerCase() === b.trim().toLowerCase();
}

/** Reviews left for the guitar with this exact listing title, newest first. */
export function reviewsForListing(reviews: ShopReview[], title: string): ShopReview[] {
  return reviews
    .filter((review) => review.rating >= 1 && sameTitle(review.guitar_name, title))
    .sort((a, b) => b.review_date.localeCompare(a.review_date));
}

/**
 * Only reviews collected on this site may be marked up for search engines. Google's
 * review rules rule out ratings gathered on another website, so the Reverb reviews are
 * shown to people on the page but left out of the structured data.
 */
export function isFirstPartyReview(review: ShopReview): boolean {
  return review.source === 'site';
}

export function averageRating(reviews: ShopReview[]): number | null {
  if (reviews.length === 0) return null;
  const mean = reviews.reduce((sum, review) => sum + review.rating, 0) / reviews.length;
  return Math.round(mean * 10) / 10;
}
