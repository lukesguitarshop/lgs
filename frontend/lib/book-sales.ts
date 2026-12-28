import type { Transaction } from './types/transaction';

/**
 * Marketplaces that send the site no orders of their own. Their sales are read from the
 * books, matched on the platform picked under Sold Via.
 */
export type BookMarketplace = 'sweetwater';

const SOLD_VIA: Record<BookMarketplace, string> = { sweetwater: 'gear exchange' };

/** One marketplace's completed sales, newest first. */
export function bookSales(transactions: Transaction[], marketplace: BookMarketplace): Transaction[] {
  return transactions
    .filter((t) => t.transactionType === 'sold' && t.soldVia?.trim().toLowerCase() === SOLD_VIA[marketplace])
    .sort((a, b) => b.date.localeCompare(a.date));
}
