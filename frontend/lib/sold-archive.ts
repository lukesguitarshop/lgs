/**
 * The sold archive, cut into pages that each have an address of their own
 * ("/sold", "/sold/page/2", ...). Every page is plain links in the HTML, so a search
 * engine can walk from the first page to every guitar the shop has sold.
 */

export interface SoldListing {
  id: string;
  listing_title: string;
  condition: string | null;
  images: string[];
  /** Set when `images` has been cut down to the lead photo; the real number of photos. */
  image_count?: number;
  price: number;
  currency: string;
  scraped_at: string;
  listed_at: string | null;
}

/** 24 fills whole rows at two and three columns, and keeps the archive to a short run of pages. */
export const SOLD_PER_PAGE = 24;

export function soldDate(listing: Pick<SoldListing, 'listed_at' | 'scraped_at'>): number {
  return new Date(listing.listed_at || listing.scraped_at).getTime();
}

export function newestFirst<T extends Pick<SoldListing, 'listed_at' | 'scraped_at'>>(listings: T[]): T[] {
  return [...listings].sort((a, b) => soldDate(b) - soldDate(a));
}

export function soldPageCount(total: number): number {
  return Math.max(1, Math.ceil(total / SOLD_PER_PAGE));
}

/** Page 1 is "/sold" itself, so the archive's front page has one address, not two. */
export function soldPagePath(page: number): string {
  return page <= 1 ? '/sold' : `/sold/page/${page}`;
}

export function soldPageOf<T>(listings: T[], page: number): T[] {
  return listings.slice((page - 1) * SOLD_PER_PAGE, page * SOLD_PER_PAGE);
}

/**
 * A card shows one photo. Sending all fifteen of every guitar's photo addresses to the
 * browser is what made the sold page nearly a megabyte.
 */
export function slimSold(listing: SoldListing): SoldListing {
  return {
    id: listing.id,
    listing_title: listing.listing_title,
    condition: listing.condition,
    images: listing.images?.slice(0, 1) ?? [],
    image_count: listing.images?.length ?? 0,
    price: listing.price,
    currency: listing.currency,
    scraped_at: listing.scraped_at,
    listed_at: listing.listed_at,
  };
}
