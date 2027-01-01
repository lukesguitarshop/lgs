'use client';

import { useCallback, useEffect, useRef, useState, type DragEvent, type ReactNode } from 'react';
import Link from 'next/link';
import { ExternalLink, FileSpreadsheet, Loader2, Mail, Receipt } from 'lucide-react';
import { api } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import {
  keptOf,
  readEbayReportFile,
  type EbayOrder,
  type EbayOrderStatus,
  type EbayReport,
  type EbayReportOrder,
} from '@/lib/ebay/orders';
import { formatOrderCurrency } from '@/lib/orders';
import { TrackingNumber } from '@/components/admin/TrackingNumber';
import { Button } from '@/components/ui/button';
import { ResponsiveTable, type ResponsiveColumn } from '@/components/ui/responsive-table';
import { useToast } from '@/components/ui/toast';

const STATUS: Record<EbayOrderStatus, { label: string; style: string }> = {
  to_ship: { label: 'To ship', style: 'bg-yellow-100 text-yellow-700' },
  shipped: { label: 'Shipped', style: 'bg-green-100 text-green-700' },
  partly_refunded: { label: 'Partly refunded', style: 'bg-red-100 text-red-700' },
  refunded: { label: 'Refunded', style: 'bg-red-100 text-red-700' },
};

const usd = (amount: number) => formatOrderCurrency(amount, 'USD');
const plural = (count: number) => `${count} order${count === 1 ? '' : 's'}`;
const errorText = (err: unknown, fallback: string) => (err as { message?: string })?.message || fallback;
// Plain days stored at midnight UTC.
const formatDay = (date: string) =>
  new Date(date).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' });

const LINK = 'inline-flex min-h-11 items-center gap-1 text-[#6E0114] hover:underline md:min-h-0';

const title = (order: EbayOrder) => (
  <p className="break-words text-xs font-medium text-[#020E1C]">
    {order.title}
    {order.quantity > 1 && ` (${order.quantity}x)`}
  </p>
);

const orderLink = (order: EbayOrder) => (
  <a
    href={`https://www.ebay.com/mesh/ord/details?orderid=${encodeURIComponent(order.orderNumber)}`}
    target="_blank"
    rel="noopener noreferrer"
    className={`${LINK} whitespace-nowrap font-mono text-xs`}
  >
    #{order.orderNumber}
    <ExternalLink className="h-3 w-3 shrink-0" />
  </a>
);

const COLUMNS: ResponsiveColumn<EbayOrder>[] = [
  {
    id: 'items',
    header: 'Order',
    priority: 'primary',
    cell: (order) => (
      <div className="max-w-[300px]">
        {title(order)}
        {orderLink(order)}
      </div>
    ),
    // A card cuts its title short, which would hide the order number of a long one.
    mobileCell: title,
  },
  { id: 'number', header: 'Order number', priority: 'key', wide: true, hideOnDesktop: true, cell: orderLink },
  {
    id: 'date',
    header: 'Date sold',
    priority: 'key',
    cell: (order) => <span className="whitespace-nowrap text-xs text-gray-600">{formatDay(order.soldOn)}</span>,
  },
  {
    id: 'buyer',
    header: 'Buyer',
    priority: 'key',
    cell: (order) => (
      <div className="text-xs">
        <p className="break-all text-[#020E1C]">{order.buyer ?? '—'}</p>
        {order.buyerState && <p className="text-gray-500">{order.buyerState}</p>}
      </div>
    ),
  },
  {
    id: 'price',
    header: 'Sold for',
    priority: 'key',
    cell: (order) => (
      <div className="text-sm">
        <p className={order.status === 'refunded' ? 'text-gray-400 line-through' : 'font-semibold text-[#020E1C]'}>
          {order.price === null ? '—' : usd(order.price)}
        </p>
        {order.shipping > 0 && <p className="text-xs text-gray-500">+ {usd(order.shipping)} shipping</p>}
        {order.status === 'partly_refunded' && <p className="text-xs text-gray-500">Kept {usd(keptOf(order))}</p>}
      </div>
    ),
  },
  {
    id: 'payout',
    header: 'Payout',
    priority: 'key',
    cell: (order) => (
      <div className="text-sm">
        <p>{order.payout === null ? '—' : usd(order.payout)}</p>
        {order.transactionId && (
          <Link href={`/finances?txn=${order.transactionId}`} className={`${LINK} text-xs`}>
            In Finances
          </Link>
        )}
      </div>
    ),
  },
  {
    id: 'status',
    header: 'Status',
    priority: 'badge',
    cell: (order) => (
      <div className="text-xs">
        <span className={`inline-flex items-center whitespace-nowrap rounded-full px-2 py-1 font-medium ${STATUS[order.status].style}`}>
          {STATUS[order.status].label}
        </span>
        {order.status === 'to_ship' && order.shipBy && <p className="mt-1 text-gray-500">By {formatDay(order.shipBy)}</p>}
      </div>
    ),
  },
  {
    id: 'tracking',
    header: 'Tracking',
    priority: 'key',
    wide: true,
    cell: (order) => (
      <div className="text-xs">
        {order.trackingNumber ? (
          <TrackingNumber carrier={order.trackingCarrier} number={order.trackingNumber} />
        ) : (
          <span className="text-gray-400">—</span>
        )}
        {order.email && (
          <a href={order.email} target="_blank" rel="noopener noreferrer" className={LINK}>
            <Mail className="h-3 w-3" />
            Sale email
          </a>
        )}
      </div>
    ),
  },
];

/** What is in a dropped report, to look over before any of it is saved. */
function ReportReview({ report, onDone, onCancel }: { report: EbayReport; onDone: () => void; onCancel: () => void }) {
  const { showToast } = useToast();
  const [kept, setKept] = useState<Set<string>>(new Set());
  const [saving, setSaving] = useState(false);
  const chosen: EbayReportOrder[] = [...report.orders, ...report.leftOut.filter((o) => kept.has(o.orderNumber))];

  const toggle = (orderNumber: string) => {
    const next = new Set(kept);
    if (!next.delete(orderNumber)) next.add(orderNumber);
    setKept(next);
  };

  const save = async () => {
    setSaving(true);
    try {
      const { added, updated, skipped } = await api.authPost<{ added: number; updated: number; skipped: number }>(
        '/admin/ebay-orders/import',
        { orders: chosen },
      );
      const parts = [`${added} added`, updated > 0 && `${updated} updated`, skipped > 0 && `${skipped} could not be read`];
      showToast(`eBay orders: ${parts.filter(Boolean).join(', ')}`, skipped > 0 ? 'error' : 'success');
      onDone();
    } catch (err) {
      showToast(errorText(err, 'The orders were not saved'), 'error');
      setSaving(false);
    }
  };

  return (
    <div className="mb-4 rounded border border-gray-300 bg-white p-4 text-sm" role="region" aria-label="Orders in this file">
      <p className="font-medium text-[#020E1C]">
        {plural(report.orders.length)} for guitars and gear
      </p>
      {report.leftOut.length > 0 && (
        <fieldset className="mt-3">
          <legend className="text-gray-600">Left out, not guitar related. Tick any that should count:</legend>
          {report.leftOut.map((order) => (
            <label key={order.orderNumber} className="flex min-h-11 cursor-pointer items-center gap-2 md:min-h-8">
              <input type="checkbox" checked={kept.has(order.orderNumber)} onChange={() => toggle(order.orderNumber)} className="h-4 w-4 shrink-0" />
              <span className="min-w-0 break-words">
                {order.title} <span className="text-gray-500">({usd(order.price)})</span>
              </span>
            </label>
          ))}
        </fieldset>
      )}
      <p className="mt-3 text-xs text-gray-500">
        Buyers&rsquo; names, addresses and phone numbers stay in your file. Finances is not changed.
      </p>
      <div className="mt-3 flex flex-wrap gap-2">
        <Button
          onClick={save}
          disabled={saving || chosen.length === 0}
          className="h-11 bg-[#6E0114] text-sm text-[#FFFFF3] hover:bg-[#580110] md:h-9"
        >
          {saving ? 'Saving...' : `Save ${plural(chosen.length)}`}
        </Button>
        <Button variant="outline" onClick={onCancel} disabled={saving} className="h-11 text-sm md:h-9">
          Cancel
        </Button>
      </div>
    </div>
  );
}

/** The shop's eBay sales, from eBay's sale emails and the Orders reports dropped here. */
export function EbayOrdersTab({ sourceSwitch }: { sourceSwitch: ReactNode }) {
  const [orders, setOrders, hadOrders] = useCachedState<EbayOrder[]>('admin:ebay-orders', []);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [toShipOnly, setToShipOnly] = useState(false);
  const [report, setReport] = useState<EbayReport | null>(null);
  const [fileError, setFileError] = useState<string | null>(null);
  const [dragging, setDragging] = useState(false);
  const input = useRef<HTMLInputElement>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setOrders(await api.authGet<EbayOrder[]>('/admin/ebay-orders'));
      setError(null);
    } catch (err) {
      setError(errorText(err, 'Could not load eBay orders'));
    } finally {
      setLoading(false);
    }
  }, [setOrders]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- shows the spinner while the orders load
    load();
  }, [load]);

  const open = async (file: File | undefined) => {
    if (!file) return;
    setReport(null);
    setFileError(null);
    try {
      setReport(await readEbayReportFile(file));
    } catch (err) {
      setFileError(errorText(err, 'This file could not be read'));
    }
  };

  const drop = (e: DragEvent) => {
    e.preventDefault();
    setDragging(false);
    open(e.dataTransfer.files[0]);
  };

  const sold = orders.filter((o) => o.status !== 'refunded');
  const total = sold.reduce((sum, o) => sum + keptOf(o), 0);
  const toShip = orders.filter((o) => o.status === 'to_ship');
  const shown = toShipOnly ? toShip : orders;

  return (
    <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          <h2 className="flex items-center gap-2 text-xl font-semibold text-[#020E1C]">
            <Receipt className="h-5 w-5" />
            All Orders
          </h2>
          <p className="mt-1 text-sm text-gray-600">Your sales on eBay. New ones come in from eBay&rsquo;s emails with the daily brief.</p>
        </div>
        <Button onClick={load} disabled={loading} variant="outline" className="text-sm">
          {loading ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Refresh'}
        </Button>
      </div>

      {sourceSwitch}

      <div
        onDragOver={(e) => {
          e.preventDefault();
          setDragging(true);
        }}
        onDragLeave={() => setDragging(false)}
        onDrop={drop}
        className={`mb-4 flex flex-wrap items-center gap-3 rounded border border-dashed p-4 ${
          dragging ? 'border-[#6E0114] bg-[#6E0114]/5' : 'border-gray-300'
        }`}
      >
        <FileSpreadsheet className="h-5 w-5 shrink-0 text-gray-500" />
        <p className="min-w-0 flex-1 basis-56 text-sm text-gray-600">
          Drop eBay&rsquo;s Orders report here to add past sales, tracking and refunds.{' '}
          <a href="https://www.ebay.com/sh/ord/?filter=status:ALL_ORDERS" target="_blank" rel="noopener noreferrer" className="text-[#6E0114] hover:underline">
            Get it on eBay
          </a>{' '}
          with Download report.
        </p>
        <Button variant="outline" onClick={() => input.current?.click()} className="h-11 text-sm md:h-9">
          Choose file
        </Button>
        <input
          ref={input}
          type="file"
          accept=".csv,.xlsx,.xls"
          aria-label="eBay Orders report"
          className="hidden"
          onChange={(e) => {
            open(e.target.files?.[0]);
            // So the same file can be picked again.
            e.target.value = '';
          }}
        />
      </div>

      {(fileError || error) && (
        <p role="alert" className="mb-4 rounded border border-red-200 bg-red-50 p-3 text-sm text-red-700">
          {fileError || error}
        </p>
      )}

      {report && (
        <ReportReview
          report={report}
          onCancel={() => setReport(null)}
          onDone={() => {
            setReport(null);
            load();
          }}
        />
      )}

      {loading && !hadOrders && orders.length === 0 ? (
        <div className="flex justify-center py-8">
          <Loader2 className="h-8 w-8 animate-spin text-gray-400" />
        </div>
      ) : orders.length === 0 ? (
        !error && <p className="py-8 text-center text-gray-500">No eBay orders yet. Drop your Orders report above to add them.</p>
      ) : (
        <>
          <div className="mb-4 flex flex-wrap items-center gap-2">
            {[false, true].map((value) => (
              <Button
                key={String(value)}
                size="sm"
                variant={toShipOnly === value ? 'default' : 'outline'}
                aria-pressed={toShipOnly === value}
                onClick={() => setToShipOnly(value)}
                className="h-11 md:h-8"
              >
                {value ? `To ship (${toShip.length})` : 'All'}
              </Button>
            ))}
            <span className="ml-1 text-sm text-gray-500">
              {sold.length} sold for {usd(total)}
              {orders.length > sold.length && `, ${orders.length - sold.length} refunded`}
            </span>
          </div>
          {shown.length === 0 ? (
            <p className="py-8 text-center text-gray-500">Nothing waiting to ship</p>
          ) : (
            <ResponsiveTable
              label="eBay orders"
              columns={COLUMNS}
              rows={shown}
              rowKey={(order) => order.orderNumber}
              rowClassName={() => 'border-b border-gray-100 hover:bg-gray-50'}
              headerRowClassName="border-b border-gray-200"
            />
          )}
        </>
      )}
    </div>
  );
}
