import { describe, expect, it } from 'vitest';
import type { CatalogListing } from './catalog';
import {
  byCondition,
  bySeries,
  byYear,
  hasPriceGuide,
  middleHalf,
  newestSalesFirst,
  priceGuidePath,
  seriesOf,
  yearSpan,
} from './price-guide';

function sale(title: string, price: number, extra: Partial<CatalogListing> = {}): CatalogListing {
  return {
    id: `${title}-${price}`,
    listing_title: title,
    condition: 'Excellent',
    images: [],
    price,
    currency: 'USD',
    scraped_at: '2025-06-01T00:00:00Z',
    listed_at: '2025-05-01T00:00:00Z',
    ...extra,
  };
}

describe('price guide', () => {
  it('needs five sales before there is a guide', () => {
    expect(hasPriceGuide(4)).toBe(false);
    expect(hasPriceGuide(5)).toBe(true);
  });

  it('builds the address under the model or the maker', () => {
    expect(priceGuidePath('Gibson', 'Les Paul')).toBe('/guitars/gibson/les-paul/prices');
    expect(priceGuidePath('Gibson')).toBe('/guitars/gibson/prices');
  });

  it('reads the series from a title, most specific first', () => {
    expect(seriesOf("Gibson Les Paul Standard '60s 2022 - Sixties Cherry")).toBe('Standard');
    expect(seriesOf("Gibson Les Paul Studio '60s Deluxe 2012")).toBe('Studio');
    expect(seriesOf('Fender American Standard Stratocaster 2008')).toBe('American Standard');
    expect(seriesOf('Gibson Adam Jones Signature Les Paul Standard 2023')).toBe('Signature');
    expect(seriesOf('PRS SE Standard 24 2019')).toBe('Standard');
    expect(seriesOf('Gibson Les Paul 2015')).toBeNull();
  });

  it('only shows a series with at least three sales, most sold first', () => {
    const rows = bySeries([
      sale('Gibson Les Paul Standard 2019', 1900),
      sale('Gibson Les Paul Standard 2020', 2000),
      sale('Gibson Les Paul Standard 2021', 2100),
      sale('Gibson Les Paul Standard 2022', 2200),
      sale('Gibson Les Paul Studio 2019', 900),
      sale('Gibson Les Paul Studio 2020', 1000),
      sale('Gibson Les Paul Studio 2021', 1100),
      sale('Gibson Les Paul Junior 2024', 999),
    ]);
    expect(rows.map((row) => row.label)).toEqual(['Standard', 'Studio']);
    expect(rows[0]).toMatchObject({ count: 4, median: 2050, low: 1900, high: 2200 });
    expect(rows[1]).toMatchObject({ count: 3, median: 1000 });
  });

  it('orders conditions best first', () => {
    const rows = byCondition([
      ...[1, 2, 3].map((n) => sale(`a${n}`, 1000 + n, { condition: 'Very Good' })),
      ...[1, 2, 3].map((n) => sale(`b${n}`, 1500 + n, { condition: 'Mint' })),
      sale('c', 500, { condition: 'Fair' }),
    ]);
    expect(rows.map((row) => row.label)).toEqual(['Mint', 'Very Good']);
  });

  it('groups by year, falling back to the recorded date', () => {
    const rows = byYear([
      ...[1, 2, 3].map((n) => sale(`a${n}`, 1000, { listed_at: '2024-03-01T00:00:00Z' })),
      ...[1, 2, 3].map((n) => sale(`b${n}`, 1200, { listed_at: null, scraped_at: '2023-03-01T00:00:00Z' })),
    ]);
    expect(rows.map((row) => row.label)).toEqual(['2023', '2024']);
  });

  it('quotes the middle half only with enough sales', () => {
    const few = [1, 2, 3, 4, 5, 6, 7].map((n) => sale(`a${n}`, n * 100));
    expect(middleHalf(few)).toBeNull();
    const nine = [1, 2, 3, 4, 5, 6, 7, 8, 9].map((n) => sale(`a${n}`, n * 100));
    expect(middleHalf(nine)).toEqual({ low: 300, high: 700 });
  });

  it('finds the span of years and sorts newest first', () => {
    const sales = [
      sale('old', 1, { listed_at: '2022-12-31T23:00:00Z' }),
      sale('new', 2, { listed_at: '2026-01-01T00:00:00Z' }),
      sale('mid', 3, { listed_at: '2024-06-01T00:00:00Z' }),
    ];
    expect(yearSpan(sales)).toEqual({ first: 2022, last: 2026 });
    expect(newestSalesFirst(sales).map((s) => s.listing_title)).toEqual(['new', 'mid', 'old']);
    expect(yearSpan([])).toBeNull();
  });
});
