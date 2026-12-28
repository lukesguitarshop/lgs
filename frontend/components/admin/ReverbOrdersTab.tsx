'use client';

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { Check, Copy, ExternalLink, Loader2, Receipt } from 'lucide-react';
import { api } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import { formatOrderCurrency, getTrackingUrl } from '@/lib/orders';
import {
  addressLines,
  needsFinanceCheck,
  reverbStatus,
  type ReverbOrder,
  type ReverbOrderAddress,
  type ReverbOrdersPage,
} from '@/lib/reverb-orders';
import { Button } from '@/components/ui/button';
import { CopyButton } from '@/components/ui/copy-button';
import { ResponsiveTable, type ResponsiveColumn } from '@/components/ui/responsive-table';
import { useToast } from '@/components/ui/toast';

const CARRIERS = ['UPS', 'USPS', 'FedEx', 'DHL'];

const STATUS_STYLE = {
  good: 'bg-green-100 text-green-700',
  waiting: 'bg-yellow-100 text-yellow-700',
  bad: 'bg-red-100 text-red-700',
};

const EMPTY: ReverbOrdersPage = { total: 0, page: 1, totalPages: 1, orders: [] };

function formatDate(date: string): string {
  return new Date(date).toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
    year: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
  });
}

function ShipTo({ address }: { address: ReverbOrderAddress }) {
  const { showToast } = useToast();
  const [copied, setCopied] = useState(false);
  const lines = addressLines(address);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(lines.join('\n'));
      setCopied(true);
      setTimeout(() => setCopied(false), 1500);
    } catch {
      showToast('Could not copy. Select the address instead.', 'error');
    }
  };

  return (
    <div className="text-xs">
      {lines.map((line, i) => (
        <p key={i} className={`break-words ${i === 0 ? 'font-medium text-[#020E1C]' : 'text-gray-600'}`}>
          {line}
        </p>
      ))}
      {address.phone && (
        <p className="flex items-center gap-1 text-gray-600">
          {address.phone}
          <CopyButton value={address.phone} label="Copy phone number" className="md:h-6 md:w-6" />
        </p>
      )}
      <Button size="sm" variant="outline" onClick={copy} className="mt-1 h-11 text-xs md:h-7">
        {copied ? <Check className="h-3 w-3 text-green-600" /> : <Copy className="h-3 w-3" />}
        {copied ? 'Copied' : 'Copy address'}
      </Button>
    </div>
  );
}

function Tracking({ order, onSaved }: { order: ReverbOrder; onSaved: () => void }) {
  const { showToast } = useToast();
  const [editing, setEditing] = useState(false);
  const [carrier, setCarrier] = useState('');
  const [number, setNumber] = useState('');
  const [saving, setSaving] = useState(false);

  if (order.trackingNumber) {
    const href = getTrackingUrl(order.trackingCarrier ?? '', order.trackingNumber);
    return (
      <div className="text-xs">
        <p className="font-medium text-[#020E1C]">{order.trackingCarrier}</p>
        <div className="flex items-center gap-1 font-mono text-gray-600">
          {href ? (
            <a href={href} target="_blank" rel="noopener noreferrer" className="break-all hover:underline">
              {order.trackingNumber}
            </a>
          ) : (
            <span className="break-all">{order.trackingNumber}</span>
          )}
          <CopyButton value={order.trackingNumber} label="Copy tracking number" className="md:h-6 md:w-6" />
        </div>
      </div>
    );
  }
  if (order.localPickup) return <span className="text-xs text-gray-500">Local pickup</span>;
  // Only a cleared order may ship.
  if (order.status !== 'paid') return <span className="text-xs text-gray-400">—</span>;

  if (!editing) {
    return (
      <button onClick={() => setEditing(true)} className="min-h-11 text-xs text-[#6E0114] hover:underline md:min-h-0">
        Add tracking
      </button>
    );
  }

  const save = async () => {
    setSaving(true);
    try {
      await api.authPost(`/admin/reverb-orders/${encodeURIComponent(order.orderNumber)}/tracking`, {
        trackingCarrier: carrier,
        trackingNumber: number.trim(),
      });
      showToast('Marked shipped on Reverb', 'success');
      setEditing(false);
      onSaved();
    } catch (err) {
      showToast((err as { message?: string }).message || 'Could not add tracking on Reverb', 'error');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="space-y-2">
      <select
        value={carrier}
        onChange={(e) => setCarrier(e.target.value)}
        aria-label="Carrier"
        className="h-11 w-full rounded border border-gray-300 px-2 text-xs md:h-7"
      >
        <option value="">Select carrier...</option>
        {CARRIERS.map((c) => (
          <option key={c} value={c}>
            {c}
          </option>
        ))}
      </select>
      <input
        type="text"
        value={number}
        onChange={(e) => setNumber(e.target.value)}
        placeholder="Tracking number"
        aria-label="Tracking number"
        className="h-11 w-full rounded border border-gray-300 px-2 text-xs md:h-7"
      />
      <p className="text-xs text-gray-500">Marks it shipped on Reverb and emails the buyer.</p>
      <div className="flex gap-1">
        <Button
          size="sm"
          onClick={save}
          disabled={saving || !carrier || !number.trim()}
          className="h-11 bg-[#6E0114] px-2 text-xs text-[#FFFFF3] hover:bg-[#580110] md:h-6"
        >
          {saving ? 'Saving...' : 'Save'}
        </Button>
        <Button
          size="sm"
          variant="outline"
          onClick={() => setEditing(false)}
          disabled={saving}
          className="h-11 px-2 text-xs md:h-6"
        >
          Cancel
        </Button>
      </div>
    </div>
  );
}

/** The shop's Reverb sales: the other half of the Orders tab, laid out like the shop's own orders. */
export function ReverbOrdersTab({ sourceSwitch }: { sourceSwitch: ReactNode }) {
  const [toShip, setToShip] = useState(false);
  const [page, setPage] = useState(1);
  const [data, setData, hadData] = useCachedState<ReverbOrdersPage>(`admin:reverb-orders:${toShip}:${page}`, EMPTY);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const latest = useRef(0);

  const load = useCallback(async () => {
    // Switching filter or page while a load is in flight: only the newest one counts.
    const request = ++latest.current;
    setLoading(true);
    try {
      const next = await api.authGet<ReverbOrdersPage>(`/admin/reverb-orders?toShip=${toShip}&page=${page}`);
      if (request !== latest.current) return;
      setData(next);
      setError(null);
    } catch (err) {
      if (request !== latest.current) return;
      setError((err as { message?: string }).message || 'Could not load orders from Reverb');
    } finally {
      if (request === latest.current) setLoading(false);
    }
  }, [toShip, page, setData]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- shows the spinner while the page or filter loads
    load();
  }, [load]);

  const columns: ResponsiveColumn<ReverbOrder>[] = [
    {
      id: 'items',
      header: 'Order',
      priority: 'primary',
      cell: (order) => (
        <div className="max-w-[220px] text-xs">
          <p className="break-words font-medium text-[#020E1C]">
            {order.title}
            {order.quantity > 1 && ` (${order.quantity}x)`}
          </p>
          {order.url ? (
            <a
              href={order.url}
              target="_blank"
              rel="noopener noreferrer"
              className="inline-flex items-center gap-1 font-mono text-[#6E0114] hover:underline"
            >
              #{order.orderNumber}
              <ExternalLink className="h-3 w-3" />
            </a>
          ) : (
            <span className="font-mono text-gray-500">#{order.orderNumber}</span>
          )}
        </div>
      ),
    },
    {
      id: 'date',
      header: 'Date',
      priority: 'key',
      cell: (order) => <span className="whitespace-nowrap text-xs text-gray-600">{formatDate(order.createdAt)}</span>,
    },
    {
      id: 'buyer',
      header: 'Buyer',
      priority: 'key',
      cell: (order) => <span className="text-sm font-medium text-[#020E1C]">{order.buyerName}</span>,
    },
    {
      id: 'address',
      header: 'Ship to',
      priority: 'key',
      wide: true,
      cell: (order) =>
        order.shippingAddress && !order.localPickup ? (
          <ShipTo address={order.shippingAddress} />
        ) : (
          <span className="text-xs text-gray-500">{order.localPickup ? 'Local pickup' : 'No address yet'}</span>
        ),
    },
    {
      id: 'total',
      header: 'Total',
      priority: 'key',
      cell: (order) => (
        <span className="font-semibold text-[#020E1C]">
          {order.total === null ? '—' : formatOrderCurrency(order.total, order.currency)}
        </span>
      ),
    },
    {
      id: 'payout',
      header: 'Payout',
      priority: 'key',
      cell: (order) => (
        <div className="text-sm">
          <p>{order.payout === null ? '—' : formatOrderCurrency(order.payout, order.payoutCurrency)}</p>
          {order.transactionId && (
            <Link
              href={`/finances?txn=${order.transactionId}`}
              className={`text-xs hover:underline ${needsFinanceCheck(order) ? 'font-medium text-red-700' : 'text-[#6E0114]'}`}
            >
              {needsFinanceCheck(order) ? 'Still sold in Finances' : 'In Finances'}
            </Link>
          )}
        </div>
      ),
    },
    {
      id: 'status',
      header: 'Status',
      priority: 'badge',
      cell: (order) => {
        const { label, tone } = reverbStatus(order.status);
        return (
          <span className={`inline-flex items-center rounded-full px-2 py-1 text-xs font-medium ${STATUS_STYLE[tone]}`}>
            {label}
          </span>
        );
      },
    },
    {
      id: 'tracking',
      header: 'Tracking',
      priority: 'key',
      wide: true,
      cell: (order) => <Tracking order={order} onSaved={load} />,
    },
  ];

  return (
    <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          <h2 className="flex items-center gap-2 text-xl font-semibold text-[#020E1C]">
            <Receipt className="h-5 w-5" />
            All Orders
          </h2>
          <p className="mt-1 text-sm text-gray-600">Your sales on Reverb</p>
        </div>
        <Button onClick={load} disabled={loading} variant="outline" className="text-sm">
          {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
        </Button>
      </div>

      {sourceSwitch}

      <div className="mb-4 flex flex-wrap items-center gap-2">
        {[false, true].map((value) => (
          <Button
            key={String(value)}
            size="sm"
            variant={toShip === value ? 'default' : 'outline'}
            aria-pressed={toShip === value}
            onClick={() => {
              setToShip(value);
              setPage(1);
            }}
            className="h-11 md:h-8"
          >
            {value ? 'To ship' : 'All'}
          </Button>
        ))}
        <span className="ml-1 text-sm text-gray-500">
          {data.total} order{data.total !== 1 ? 's' : ''}
        </span>
      </div>

      {error && (
        <p role="alert" className="mb-4 rounded border border-red-200 bg-red-50 p-3 text-sm text-red-700">
          {error}
        </p>
      )}

      {loading && !hadData ? (
        <div className="flex justify-center py-8">
          <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
        </div>
      ) : data.orders.length === 0 ? (
        !error && (
          <p className="py-8 text-center text-gray-500">{toShip ? 'Nothing waiting to ship' : 'No Reverb orders yet'}</p>
        )
      ) : (
        <ResponsiveTable
          label="Reverb orders"
          columns={columns}
          rows={data.orders}
          rowKey={(order) => order.orderNumber}
          rowClassName={() => 'border-b border-gray-100 hover:bg-gray-50'}
          headerRowClassName="border-b border-gray-200"
        />
      )}

      {data.totalPages > 1 && (
        <div className="mt-4 flex items-center justify-center gap-3 text-sm text-gray-600">
          <Button variant="outline" disabled={page <= 1 || loading} onClick={() => setPage(page - 1)}>
            Newer
          </Button>
          Page {page} of {data.totalPages}
          <Button variant="outline" disabled={page >= data.totalPages || loading} onClick={() => setPage(page + 1)}>
            Older
          </Button>
        </div>
      )}
    </div>
  );
}
