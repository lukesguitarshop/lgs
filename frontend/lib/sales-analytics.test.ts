import { describe, expect, it } from 'vitest';
import { best, monthValue, priceBandLabel } from './sales-analytics';

const bucket = (sales: number, profit = 0) => ({ sales, revenue: 0, profit, average_profit: sales ? profit / sales : 0 });

describe('best', () => {
  it('picks the highest, and the first on a tie', () => {
    const rows = [{ n: 'a', v: 2 }, { n: 'b', v: 5 }, { n: 'c', v: 5 }];
    expect(best(rows, (r) => r.v)?.n).toBe('b');
  });

  it('is null when nothing has a value', () => {
    expect(best([{ v: 0 }, { v: 0 }], (r) => r.v)).toBeNull();
    expect(best([], () => 1)).toBeNull();
  });
});

describe('monthValue', () => {
  const row = { month: 11, totals: bucket(6, 1200), occurrences: 2, sales_per_year: 3, profit_per_year: 600 };

  it('uses per-year figures for sales and profit', () => {
    expect(monthValue(row, 'sales')).toBe(3);
    expect(monthValue(row, 'profit')).toBe(600);
  });

  it('uses the plain average for profit per sale', () => {
    expect(monthValue(row, 'average_profit')).toBe(200);
  });
});

describe('priceBandLabel', () => {
  it('names the bottom, middle and top bands', () => {
    expect(priceBandLabel(0, 500)).toBe('Under $500');
    expect(priceBandLabel(1000, 1500)).toBe('$1,000 – $1,499');
    expect(priceBandLabel(3000, null)).toBe('$3,000 and up');
  });
});
