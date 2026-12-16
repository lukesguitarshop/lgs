import { priceStats, type CatalogListing } from './catalog';
import { modelPath } from './models';
import { brandPath } from './seo';

/**
 * Price guides: what a maker's or a model's guitars have gone for in this shop, worked
 * out from the sold archive. Nothing here is written by hand per page, and no figure
 * is shown unless there are enough sales behind it to mean something.
 */

/** Fewer sales than this and there is no guide: a "typical price" of three guitars is noise. */
export const MIN_SALES_FOR_GUIDE = 5;
/** A row of a breakdown ("Mint", "2024", "Studio") needs this many sales to be shown. */
export const MIN_SALES_PER_ROW = 3;
/** The middle half is only quoted once the quartiles are not just the two end guitars. */
const MIN_SALES_FOR_MIDDLE_HALF = 8;

export function hasPriceGuide(soldCount: number): boolean {
  return soldCount >= MIN_SALES_FOR_GUIDE;
}

export function priceGuidePath(brand: string, model?: string | null): string {
  return `${model ? modelPath(brand, model) : brandPath(brand)}/prices`;
}

export interface GuideRow {
  label: string;
  count: number;
  median: number;
  low: number;
  high: number;
  href?: string;
}

export function guideRow(label: string, listings: CatalogListing[], href?: string): GuideRow | null {
  const stats = priceStats(listings);
  if (!stats) return null;
  return { label, count: listings.length, ...stats, ...(href && { href }) };
}

function rowsFrom(groups: Map<string, CatalogListing[]>): GuideRow[] {
  const rows: GuideRow[] = [];
  for (const [label, listings] of groups) {
    if (listings.length < MIN_SALES_PER_ROW) continue;
    const row = guideRow(label, listings);
    if (row) rows.push(row);
  }
  return rows;
}

function groupBy(
  listings: CatalogListing[],
  key: (listing: CatalogListing) => string | null,
): Map<string, CatalogListing[]> {
  const groups = new Map<string, CatalogListing[]>();
  for (const listing of listings) {
    const label = key(listing);
    if (label === null) continue;
    const group = groups.get(label);
    if (group) group.push(listing);
    else groups.set(label, [listing]);
  }
  return groups;
}

/**
 * The trim level a title names. Hand-kept and matched in order, so the more specific
 * name wins ("American Standard" before "Standard", "Studio" before "Deluxe"). A title
 * that names none of them is simply left out of the series table.
 */
const SERIES: { label: string; match: RegExp }[] = [
  { label: 'Custom Shop', match: /\bcustom shop\b/i },
  { label: 'Signature', match: /\b(signature|artist series)\b/i },
  { label: 'American Professional', match: /\bamerican professional\b/i },
  { label: 'American Ultra', match: /\bamerican ultra\b/i },
  { label: 'American Vintage', match: /\bamerican vintage\b/i },
  { label: 'American Original', match: /\bamerican original\b/i },
  { label: 'American Performer', match: /\bamerican performer\b/i },
  { label: 'American Special', match: /\bamerican special\b/i },
  { label: 'American Standard', match: /\bamerican standard\b/i },
  { label: 'American Deluxe', match: /\bamerican deluxe\b/i },
  { label: 'Player', match: /\bplayer\b/i },
  { label: 'Traditional', match: /\btraditional\b/i },
  { label: 'Studio', match: /\bstudio\b/i },
  { label: 'Tribute', match: /\btribute\b/i },
  { label: 'Classic', match: /\bclassic\b/i },
  { label: 'Modern', match: /\bmodern\b/i },
  { label: 'Supreme', match: /\bsupreme\b/i },
  { label: 'Junior', match: /\bjunior\b/i },
  { label: 'Special', match: /\bspecial\b/i },
  { label: 'Standard', match: /\bstandard\b/i },
  { label: 'Custom', match: /\bcustom\b/i },
  { label: 'Deluxe', match: /\bdeluxe\b/i },
  { label: 'SE', match: /\bSE\b/ },
  { label: 'Prestige', match: /\bprestige\b/i },
  { label: 'Pro Series', match: /\bpro series\b/i },
];

export function seriesOf(title: string): string | null {
  return SERIES.find((entry) => entry.match.test(title))?.label ?? null;
}

/** Most-sold series first. */
export function bySeries(listings: CatalogListing[]): GuideRow[] {
  return rowsFrom(groupBy(listings, (listing) => seriesOf(listing.listing_title))).sort(
    (a, b) => b.count - a.count || b.median - a.median,
  );
}

const CONDITION_ORDER = ['Brand New', 'Mint', 'Excellent', 'Very Good', 'Good', 'Fair', 'Poor'];

/** Best condition first. */
export function byCondition(listings: CatalogListing[]): GuideRow[] {
  const rank = (label: string) => {
    const index = CONDITION_ORDER.indexOf(label);
    return index === -1 ? CONDITION_ORDER.length : index;
  };
  return rowsFrom(groupBy(listings, (listing) => listing.condition || null)).sort(
    (a, b) => rank(a.label) - rank(b.label),
  );
}

/** The date the archive files a sale under: when it was listed, else when it was recorded. */
export function saleDate(listing: Pick<CatalogListing, 'listed_at' | 'scraped_at'>): Date {
  return new Date(listing.listed_at || listing.scraped_at);
}

/** Oldest year first. Years are UTC so the server and a browser never disagree. */
export function byYear(listings: CatalogListing[]): GuideRow[] {
  return rowsFrom(
    groupBy(listings, (listing) => {
      const year = saleDate(listing).getUTCFullYear();
      return Number.isFinite(year) ? String(year) : null;
    }),
  ).sort((a, b) => a.label.localeCompare(b.label));
}

/** The prices the middle half of the sales fell between, or null with too few sales. */
export function middleHalf(listings: CatalogListing[]): { low: number; high: number } | null {
  const prices = listings
    .map((listing) => listing.price)
    .filter((price) => price > 0)
    .sort((a, b) => a - b);
  if (prices.length < MIN_SALES_FOR_MIDDLE_HALF) return null;
  const at = (fraction: number) => {
    const position = (prices.length - 1) * fraction;
    const below = Math.floor(position);
    const above = Math.ceil(position);
    return prices[below] + (prices[above] - prices[below]) * (position - below);
  };
  return { low: Math.round(at(0.25)), high: Math.round(at(0.75)) };
}

/** First and last year with a sale, for "sold between 2022 and 2026". */
export function yearSpan(listings: CatalogListing[]): { first: number; last: number } | null {
  const years = listings
    .map((listing) => saleDate(listing).getUTCFullYear())
    .filter((year) => Number.isFinite(year));
  if (years.length === 0) return null;
  return { first: Math.min(...years), last: Math.max(...years) };
}

export function newestSalesFirst(listings: CatalogListing[]): CatalogListing[] {
  return [...listings].sort((a, b) => saleDate(b).getTime() - saleDate(a).getTime());
}
