import type { SalesAnalytics, SalesBucket } from './api';

/** What the sales charts can measure. */
export type SalesMetric = 'sales' | 'profit' | 'average_profit';

export const WEEKDAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
export const MONTHS = [
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
];

export function metricValue(bucket: SalesBucket, metric: SalesMetric): number {
  return bucket[metric];
}

/**
 * A month's value on the time-of-year chart. Across several years, sales and profit are
 * shown per year, so a month the shop has been open for fewer times isn't short-changed.
 */
export function monthValue(row: SalesAnalytics['by_month'][number], metric: SalesMetric): number {
  if (metric === 'sales') return row.sales_per_year;
  if (metric === 'profit') return row.profit_per_year;
  return row.totals.average_profit;
}

/** The entry with the highest value, or null when every value is zero. First wins a tie. */
export function best<T>(rows: T[], value: (row: T) => number): T | null {
  let top: T | null = null;
  let topValue = 0;
  for (const row of rows) {
    const v = value(row);
    if (v > topValue) {
      top = row;
      topValue = v;
    }
  }
  return top;
}

/** "$500 – $999", "Under $500", "$3,000 and up". */
export function priceBandLabel(min: number, max: number | null): string {
  const dollars = (n: number) => `$${n.toLocaleString('en-US')}`;
  if (max === null) return `${dollars(min)} and up`;
  if (min === 0) return `Under ${dollars(max)}`;
  return `${dollars(min)} – ${dollars(max - 1)}`;
}
