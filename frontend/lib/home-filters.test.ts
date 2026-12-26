import { describe, expect, it } from 'vitest';
import { homeFiltersQuery, parseHomeFilters } from './home-filters';

describe('home filters', () => {
  it('reads every filter out of the address and writes the same address back', () => {
    const query = 'q=les+paul&conditions=Excellent%2CMint&minPrice=500&maxPrice=2000&sort=price-low&page=2';
    expect(homeFiltersQuery(parseHomeFilters(`?${query}`))).toBe(query);
  });

  it('is empty with nothing set, ignoring parameters that are not filters', () => {
    expect(homeFiltersQuery(parseHomeFilters('?from=tiktok&gclid=x'))).toBe('');
  });

  it('falls back on nonsense', () => {
    expect(parseHomeFilters('?sort=bogus&page=-3')).toMatchObject({ sort: 'newest', page: 1 });
  });
});
