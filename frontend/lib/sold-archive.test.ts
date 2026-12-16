import { describe, expect, it } from 'vitest';
import {
  SOLD_PER_PAGE,
  newestFirst,
  slimSold,
  soldPageCount,
  soldPageOf,
  soldPagePath,
  type SoldListing,
} from './sold-archive';

function listing(id: string, listedAt: string | null, scrapedAt = '2024-01-01T00:00:00Z'): SoldListing {
  return {
    id,
    listing_title: `Guitar ${id}`,
    condition: 'Excellent',
    images: ['a.jpg', 'b.jpg', 'c.jpg'],
    price: 1000,
    currency: 'USD',
    scraped_at: scrapedAt,
    listed_at: listedAt,
  };
}

describe('sold archive paging', () => {
  it('gives page 1 the bare address', () => {
    expect(soldPagePath(1)).toBe('/sold');
    expect(soldPagePath(3)).toBe('/sold/page/3');
  });

  it('counts pages, never fewer than one', () => {
    expect(soldPageCount(0)).toBe(1);
    expect(soldPageCount(SOLD_PER_PAGE)).toBe(1);
    expect(soldPageCount(SOLD_PER_PAGE + 1)).toBe(2);
  });

  it('puts every listing on exactly one page', () => {
    const all = Array.from({ length: SOLD_PER_PAGE * 2 + 5 }, (_, i) => i);
    const pages = [1, 2, 3].map((page) => soldPageOf(all, page));
    expect(pages.map((page) => page.length)).toEqual([SOLD_PER_PAGE, SOLD_PER_PAGE, 5]);
    expect(pages.flat()).toEqual(all);
    expect(soldPageOf(all, 4)).toEqual([]);
  });

  it('sorts newest first, falling back to the scrape date', () => {
    const sorted = newestFirst([
      listing('old', '2023-05-01T00:00:00Z'),
      listing('undated', null, '2025-02-01T00:00:00Z'),
      listing('new', '2026-01-01T00:00:00Z'),
    ]);
    expect(sorted.map((l) => l.id)).toEqual(['new', 'undated', 'old']);
  });

  it('keeps one photo and remembers how many there were', () => {
    const slim = slimSold(listing('a', null));
    expect(slim.images).toEqual(['a.jpg']);
    expect(slim.image_count).toBe(3);
  });
});
