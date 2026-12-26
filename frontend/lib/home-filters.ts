/** The home page grid's filters, as carried in its address. */

export type SortOption = 'newest' | 'oldest' | 'price-low' | 'price-high' | 'alpha';

export interface HomeFilters {
  q: string;
  conditions: string[];
  minPrice: string;
  maxPrice: string;
  sort: SortOption;
  page: number;
}

const SORT_OPTIONS: SortOption[] = ['newest', 'oldest', 'price-low', 'price-high', 'alpha'];

export function parseHomeFilters(search: string): HomeFilters {
  const params = new URLSearchParams(search);
  const sort = params.get('sort') as SortOption;
  const page = parseInt(params.get('page') || '1', 10);

  return {
    q: params.get('q') ?? '',
    conditions: (params.get('conditions') ?? '').split(',').filter(Boolean),
    minPrice: params.get('minPrice') ?? '',
    maxPrice: params.get('maxPrice') ?? '',
    sort: SORT_OPTIONS.includes(sort) ? sort : 'newest',
    page: Number.isFinite(page) && page > 0 ? page : 1,
  };
}

/** The other direction. Defaults are left out, so no filters is an empty string. */
export function homeFiltersQuery(filters: HomeFilters): string {
  const params = new URLSearchParams();
  if (filters.q) params.set('q', filters.q);
  if (filters.conditions.length > 0) params.set('conditions', filters.conditions.join(','));
  if (filters.minPrice) params.set('minPrice', filters.minPrice);
  if (filters.maxPrice) params.set('maxPrice', filters.maxPrice);
  if (filters.sort !== 'newest') params.set('sort', filters.sort);
  if (filters.page > 1) params.set('page', filters.page.toString());
  return params.toString();
}
