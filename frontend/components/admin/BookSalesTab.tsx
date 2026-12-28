'use client';

import { useCallback, useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { Loader2, Receipt } from 'lucide-react';
import { api } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import { bookSales, type BookMarketplace } from '@/lib/book-sales';
import { formatOrderCurrency } from '@/lib/orders';
import type { Transaction } from '@/lib/types/transaction';
import { TrackingNumber } from '@/components/admin/TrackingNumber';
import { Button } from '@/components/ui/button';
import { ResponsiveTable, type ResponsiveColumn } from '@/components/ui/responsive-table';

const COPY: Record<BookMarketplace, { subtitle: string; platform: string }> = {
  sweetwater: { subtitle: 'Your sales on Sweetwater Gear Exchange, from Finances', platform: 'Gear Exchange' },
};

const COLUMNS: ResponsiveColumn<Transaction>[] = [
  {
    id: 'guitar',
    header: 'Order',
    priority: 'primary',
    cell: (sale) => <p className="max-w-[320px] break-words text-xs font-medium text-[#020E1C]">{sale.guitarName}</p>,
  },
  {
    id: 'date',
    header: 'Date sold',
    priority: 'key',
    // Finance dates are plain days stored at midnight UTC.
    cell: (sale) => (
      <span className="whitespace-nowrap text-xs text-gray-600">
        {new Date(sale.date).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })}
      </span>
    ),
  },
  {
    id: 'payout',
    header: 'Payout',
    priority: 'key',
    cell: (sale) => (
      <div className="text-sm">
        <p className="font-semibold text-[#020E1C]">{sale.revenue === null ? '—' : formatOrderCurrency(sale.revenue, 'USD')}</p>
        {sale.salePrice !== null && (
          <p className="text-xs text-gray-500">Sold for {formatOrderCurrency(sale.salePrice, 'USD')}</p>
        )}
        <Link href={`/finances?txn=${sale.id}`} className="text-xs text-[#6E0114] hover:underline">
          In Finances
        </Link>
      </div>
    ),
  },
  {
    id: 'tracking',
    header: 'Tracking',
    priority: 'key',
    wide: true,
    cell: (sale) =>
      sale.trackingNumber ? (
        <TrackingNumber carrier={sale.trackingCarrier} number={sale.trackingNumber} />
      ) : (
        <span className="text-xs text-gray-500">None saved</span>
      ),
  },
];

/** Sales on a marketplace the site can't read orders from, taken from the books instead. */
export function BookSalesTab({ marketplace, sourceSwitch }: { marketplace: BookMarketplace; sourceSwitch: ReactNode }) {
  const [transactions, setTransactions, hadTransactions] = useCachedState<Transaction[]>('finance:transactions', []);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setTransactions(await api.authGet<Transaction[]>('/admin/transactions'));
      setError(null);
    } catch (err) {
      setError((err as { message?: string }).message || 'Could not load sales');
    } finally {
      setLoading(false);
    }
  }, [setTransactions]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- shows the spinner while the sales load
    load();
  }, [load]);

  const { subtitle, platform } = COPY[marketplace];
  const sales = bookSales(transactions, marketplace);

  return (
    <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          <h2 className="flex items-center gap-2 text-xl font-semibold text-[#020E1C]">
            <Receipt className="h-5 w-5" />
            All Orders
          </h2>
          <p className="mt-1 text-sm text-gray-600">{subtitle}</p>
        </div>
        <Button onClick={load} disabled={loading} variant="outline" className="text-sm">
          {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
        </Button>
      </div>

      {sourceSwitch}

      {error && (
        <p role="alert" className="mb-4 rounded border border-red-200 bg-red-50 p-3 text-sm text-red-700">
          {error}
        </p>
      )}

      {loading && !hadTransactions && transactions.length === 0 ? (
        <div className="flex justify-center py-8">
          <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
        </div>
      ) : sales.length === 0 ? (
        !error && (
          <p className="py-8 text-center text-gray-500">
            No sales yet. Mark a guitar sold via {platform} in Finances and it shows here.
          </p>
        )
      ) : (
        <>
          <p className="mb-4 text-sm text-gray-500">
            {sales.length} order{sales.length !== 1 ? 's' : ''}
          </p>
          <ResponsiveTable
            label={`${platform} orders`}
            columns={COLUMNS}
            rows={sales}
            rowKey={(sale) => sale.id}
            rowClassName={() => 'border-b border-gray-100 hover:bg-gray-50'}
            headerRowClassName="border-b border-gray-200"
          />
        </>
      )}
    </div>
  );
}
