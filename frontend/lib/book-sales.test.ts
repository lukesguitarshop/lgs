import { describe, expect, it } from 'vitest';
import { bookSales } from './book-sales';
import type { Transaction } from './types/transaction';

const sale = (id: string, over: Partial<Transaction>) =>
  ({ id, transactionType: 'sold', soldVia: 'Gear Exchange', date: '2026-01-01T00:00:00Z', ...over }) as Transaction;

describe('bookSales', () => {
  const books = [
    sale('older', {}),
    sale('newer', { date: '2026-12-12T00:00:00Z' }),
    sale('ebay', { soldVia: 'eBay' }),
    sale('reverb', { soldVia: 'Reverb' }),
    sale('unsold', { transactionType: 'for_sale' }),
    sale('blank', { soldVia: null }),
  ];

  it('lists only that marketplace, newest first, without unsold guitars', () => {
    expect(bookSales(books, 'sweetwater').map((t) => t.id)).toEqual(['newer', 'older']);
  });
});
