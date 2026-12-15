'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { ExternalLink, Loader2, RefreshCw } from 'lucide-react';
import { api } from '@/lib/api';
import { useCachedState } from '@/lib/admin-cache';
import { Button } from '@/components/ui/button';
import { useToast } from '@/components/ui/toast';
import { formatMerchPrice } from '@/lib/merch';

interface AdminMerchProduct {
  id: string;
  name: string;
  description: string | null;
  image: string | null;
  active: boolean;
  variantCount: number;
  colors: string[];
  sizes: string[];
  priceFrom: number;
  priceTo: number;
  compareAtPrice: number | null;
  currency: string;
  syncedAt: string;
}

interface AdminMerchOrder {
  id: string;
  createdAt: string;
  buyerName: string;
  buyerEmail: string;
  items: { title: string; quantity: number; price: number }[];
  total: number;
  shipping: number;
  currency: string;
  status: string;
  adminNotes: string | null;
  trackingCarrier: string | null;
  trackingNumber: string | null;
  printfulStatus: string;
  printfulOrderId: number | null;
  printfulCost: number | null;
  printfulError: string | null;
  trackingUrl: string | null;
  profit: number | null;
  canSubmit: boolean;
}

interface MerchOverview {
  printfulConnected: boolean;
  webhookSecretSet: boolean;
  autoConfirm: boolean;
  products: AdminMerchProduct[];
  orders: AdminMerchOrder[];
}

interface SyncResult {
  products: number;
  added: number;
  hidden: number;
  variants: number;
  skippedVariants: number;
}

const EMPTY: MerchOverview = {
  printfulConnected: false,
  webhookSecretSet: false,
  autoConfirm: true,
  products: [],
  orders: [],
};

/** Printful's status words, and the site's own three, in plain English. */
const PRINTFUL_STATUS: Record<string, { label: string; tone: 'ok' | 'wait' | 'bad' }> = {
  not_submitted: { label: 'Not sent to Printful', tone: 'bad' },
  submitting: { label: 'Sending…', tone: 'wait' },
  submit_failed: { label: 'Printful refused it', tone: 'bad' },
  draft: { label: 'Draft — confirm in Printful', tone: 'wait' },
  pending: { label: 'Waiting to print', tone: 'wait' },
  inprocess: { label: 'Printing', tone: 'wait' },
  onhold: { label: 'On hold at Printful', tone: 'bad' },
  partial: { label: 'Partly shipped', tone: 'wait' },
  fulfilled: { label: 'Shipped', tone: 'ok' },
  failed: { label: 'Failed at Printful', tone: 'bad' },
  canceled: { label: 'Cancelled at Printful', tone: 'bad' },
};

const TONE_CLASS = {
  ok: 'bg-foreground text-background',
  wait: 'border border-foreground/30 text-foreground/75',
  bad: 'bg-primary text-primary-foreground',
};

function money(amount: number, currency: string): string {
  return new Intl.NumberFormat('en-US', { style: 'currency', currency: currency || 'USD' }).format(amount);
}

function errorText(err: unknown, fallback: string): string {
  return err instanceof Error && err.message ? err.message : fallback;
}

/**
 * Merch back office: connect to Printful, pull the products in, choose which are on
 * sale, and see what each order cost and made. Products are designed and priced in
 * Printful itself; this page only mirrors them.
 */
export default function MerchTab() {
  const { showToast } = useToast();
  const [data, setData, hadData] = useCachedState<MerchOverview>('tools:merch', EMPTY);
  const [loading, setLoading] = useState(!hadData);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [syncing, setSyncing] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [descriptions, setDescriptions] = useState<Record<string, string>>({});
  const [regularPrices, setRegularPrices] = useState<Record<string, string>>({});

  const load = useCallback(async () => {
    try {
      setData(await api.authGet<MerchOverview>('/admin/merch'));
      setLoadError(null);
    } catch (err) {
      setLoadError(errorText(err, 'Could not load merch.'));
    } finally {
      setLoading(false);
    }
  }, [setData]);

  useEffect(() => {
    void load();
  }, [load]);

  const sync = async () => {
    setSyncing(true);
    try {
      const result = await api.authPost<SyncResult>('/admin/merch/sync', {});
      const parts = [`${result.products} product${result.products === 1 ? '' : 's'} synced`];
      if (result.added > 0) parts.push(`${result.added} new (hidden until you switch them on)`);
      if (result.hidden > 0) parts.push(`${result.hidden} taken off sale because Printful no longer has them`);
      if (result.skippedVariants > 0) parts.push(`${result.skippedVariants} variant${result.skippedVariants === 1 ? '' : 's'} skipped for having no retail price`);
      showToast(parts.join(' · '), 'success', 6000);
      await load();
    } catch (err) {
      showToast(errorText(err, 'Sync failed.'), 'error', 6000);
    } finally {
      setSyncing(false);
    }
  };

  const act = async (key: string, run: () => Promise<unknown>, done: string) => {
    setBusy(key);
    try {
      await run();
      showToast(done, 'success');
      await load();
    } catch (err) {
      showToast(errorText(err, 'That did not work.'), 'error', 6000);
      await load();
    } finally {
      setBusy(null);
    }
  };

  if (loading) {
    return (
      <div className="flex justify-center py-16">
        <Loader2 className="h-6 w-6 animate-spin text-foreground/50" />
      </div>
    );
  }

  if (loadError && !hadData) {
    return <p className="py-8 text-center text-primary">{loadError}</p>;
  }

  const sold = data.orders.filter((order) => order.status !== 'cancelled');
  const revenue = sold.reduce((sum, order) => sum + order.total, 0);
  const priced = sold.filter((order) => order.profit !== null);
  const profit = priced.reduce((sum, order) => sum + (order.profit ?? 0), 0);
  const stuck = data.orders.filter(
    (order) => order.status !== 'cancelled' && PRINTFUL_STATUS[order.printfulStatus]?.tone === 'bad'
  );

  return (
    <div className="space-y-8">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-foreground">Merch</h2>
          <p className="mt-1 max-w-[62ch] text-sm text-foreground/65">
            Shirts and sweatshirts printed and shipped by Printful. Design a product and set its
            retail price in Printful, then sync to bring it here.
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button onClick={sync} disabled={syncing || !data.printfulConnected}>
            {syncing ? <Loader2 className="mr-2 h-4 w-4 animate-spin" /> : <RefreshCw className="mr-2 h-4 w-4" />}
            Sync from Printful
          </Button>
          {data.printfulConnected && data.webhookSecretSet && (
            <Button
              variant="outline"
              disabled={busy === 'webhook'}
              onClick={() =>
                act('webhook', () => api.authPost('/admin/merch/webhook', {}), 'Printful will now report shipments here.')
              }
            >
              Connect shipping updates
            </Button>
          )}
        </div>
      </div>

      {!data.printfulConnected && (
        <div className="bg-muted-foreground px-4 py-3.5 text-foreground">
          <p className="label-mono-sm text-foreground/60">Not connected</p>
          <p className="mt-1 text-[15px] leading-[1.5]">
            Printful is not connected yet. Create a private token in Printful&apos;s developer portal and
            save it as the <code>Printful__ApiToken</code> secret on the API server. Until then nothing
            can be synced or sold.
          </p>
        </div>
      )}

      {data.printfulConnected && !data.autoConfirm && (
        <div className="bg-muted-foreground px-4 py-3.5 text-foreground">
          <p className="label-mono-sm text-foreground/60">Test mode</p>
          <p className="mt-1 text-[15px] leading-[1.5]">
            Orders are sent to Printful as drafts and are not printed until you confirm them there.
          </p>
        </div>
      )}

      {stuck.length > 0 && (
        <div className="bg-primary px-4 py-3.5 text-primary-foreground">
          <p className="label-mono-sm text-primary-foreground/70">Needs attention</p>
          <p className="mt-1 text-[15px] leading-[1.5]">
            {stuck.length === 1 ? 'One paid order is' : `${stuck.length} paid orders are`} not being made.
            See the orders below.
          </p>
        </div>
      )}

      {sold.length > 0 && (
        <dl className="grid grid-cols-3 border border-foreground/15">
          {[
            { label: 'Orders', value: String(sold.length) },
            { label: 'Taken', value: money(revenue, sold[0].currency) },
            {
              label: priced.length < sold.length ? `Profit (${priced.length} of ${sold.length} costed)` : 'Profit',
              value: priced.length > 0 ? money(profit, sold[0].currency) : '—',
            },
          ].map((stat, index) => (
            <div key={stat.label} className={`px-4 py-3 ${index > 0 ? 'border-l border-foreground/15' : ''}`}>
              <dd className="text-xl font-semibold tabular-nums text-foreground">{stat.value}</dd>
              <dt className="label-mono-sm mt-1 text-foreground/55">{stat.label}</dt>
            </div>
          ))}
        </dl>
      )}

      <section>
        <h3 className="label-mono mb-3 text-primary">Products</h3>
        {data.products.length === 0 ? (
          <p className="border border-foreground/15 px-4 py-6 text-center text-sm text-foreground/60">
            No products yet. Add one in Printful, give each size a retail price, then press Sync.
          </p>
        ) : (
          <ul className="divide-y divide-foreground/15 border border-foreground/15">
            {data.products.map((product) => {
              const draft = descriptions[product.id] ?? product.description ?? '';
              const dirty = draft !== (product.description ?? '');
              const savedRegular = product.compareAtPrice ? String(product.compareAtPrice) : '';
              const regularDraft = regularPrices[product.id] ?? savedRegular;
              const regularDirty = regularDraft.trim() !== savedRegular;
              return (
                <li key={product.id} className="grid gap-3 p-4 md:grid-cols-[72px_1fr_auto] md:items-start">
                  <div className="photo-panel relative h-[72px] w-[72px] overflow-hidden border border-foreground/15">
                    {product.image && (
                      // eslint-disable-next-line @next/next/no-img-element
                      <img src={product.image} alt="" className="absolute inset-0 h-full w-full object-cover" />
                    )}
                  </div>
                  <div className="min-w-0">
                    <p className="font-semibold text-foreground">
                      {product.name}{' '}
                      {product.active && (
                        <Link
                          href={`/merch/${product.id}`}
                          target="_blank"
                          className="ml-1 inline-flex items-center gap-1 text-sm font-normal text-primary"
                        >
                          View <ExternalLink className="h-3.5 w-3.5" />
                        </Link>
                      )}
                    </p>
                    <p className="mt-1 text-sm text-foreground/65">
                      {product.variantCount === 0
                        ? 'Nothing to sell: no size has a retail price in Printful.'
                        : [
                            product.priceTo > product.priceFrom
                              ? `${formatMerchPrice(product.priceFrom, product.currency)} – ${formatMerchPrice(product.priceTo, product.currency)}`
                              : formatMerchPrice(product.priceFrom, product.currency),
                            product.colors.join(', '),
                            product.sizes.join(' '),
                          ]
                            .filter(Boolean)
                            .join(' · ')}
                    </p>
                    <textarea
                      value={draft}
                      onChange={(e) => setDescriptions((prev) => ({ ...prev, [product.id]: e.target.value }))}
                      placeholder="Description shown on the product page (optional)"
                      rows={2}
                      maxLength={2000}
                      className="mt-3 w-full border border-foreground/25 bg-background px-3 py-2 text-sm text-foreground focus-visible:border-primary focus-visible:outline-none"
                    />
                    {dirty && (
                      <Button
                        size="sm"
                        variant="outline"
                        className="mt-2"
                        disabled={busy === `desc-${product.id}`}
                        onClick={() =>
                          act(
                            `desc-${product.id}`,
                            () => api.authPatch(`/admin/merch/products/${product.id}`, { description: draft }),
                            'Description saved.'
                          )
                        }
                      >
                        Save description
                      </Button>
                    )}
                    <div className="mt-3 flex flex-wrap items-center gap-2">
                      <label htmlFor={`regular-${product.id}`} className="text-sm text-foreground/65">
                        Regular price (shown crossed out)
                      </label>
                      <span className="text-sm text-foreground/65">$</span>
                      <input
                        id={`regular-${product.id}`}
                        type="number"
                        inputMode="decimal"
                        min={0}
                        step="0.01"
                        value={regularDraft}
                        onChange={(e) => setRegularPrices((prev) => ({ ...prev, [product.id]: e.target.value }))}
                        placeholder="none"
                        className="h-9 w-24 border border-foreground/25 bg-background px-2 text-sm text-foreground focus-visible:border-primary focus-visible:outline-none"
                      />
                      {regularDirty && (
                        <Button
                          size="sm"
                          variant="outline"
                          disabled={busy === `regular-${product.id}`}
                          onClick={() =>
                            act(
                              `regular-${product.id}`,
                              () =>
                                api.authPatch(`/admin/merch/products/${product.id}`, {
                                  compareAtPrice: Number(regularDraft) || 0,
                                }),
                              Number(regularDraft) > 0 ? 'Regular price saved.' : 'Regular price removed.'
                            )
                          }
                        >
                          Save
                        </Button>
                      )}
                    </div>
                  </div>
                  <div className="flex items-center gap-3 md:flex-col md:items-end">
                    <span
                      className={`label-mono-sm px-2 py-1 ${product.active ? TONE_CLASS.ok : TONE_CLASS.wait}`}
                    >
                      {product.active ? 'On sale' : 'Hidden'}
                    </span>
                    <Button
                      size="sm"
                      variant={product.active ? 'outline' : 'default'}
                      disabled={busy === `active-${product.id}` || (!product.active && product.variantCount === 0)}
                      onClick={() =>
                        act(
                          `active-${product.id}`,
                          () => api.authPatch(`/admin/merch/products/${product.id}`, { active: !product.active }),
                          product.active ? 'Taken off sale.' : 'Now on sale.'
                        )
                      }
                    >
                      {product.active ? 'Take off sale' : 'Put on sale'}
                    </Button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </section>

      <section>
        <h3 className="label-mono mb-3 text-primary">Orders</h3>
        {data.orders.length === 0 ? (
          <p className="border border-foreground/15 px-4 py-6 text-center text-sm text-foreground/60">
            No merch orders yet.
          </p>
        ) : (
          <ul className="divide-y divide-foreground/15 border border-foreground/15">
            {data.orders.map((order) => {
              const status = PRINTFUL_STATUS[order.printfulStatus] ?? { label: order.printfulStatus, tone: 'wait' as const };
              return (
                <li key={order.id} className="p-4">
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div className="min-w-0">
                      <p className="font-semibold text-foreground">
                        <Link href={`/order/${order.id}`} className="hover:text-primary">
                          #{order.id.slice(-8).toUpperCase()}
                        </Link>{' '}
                        <span className="font-normal text-foreground/65">
                          · {order.buyerName || order.buyerEmail || 'Unknown buyer'} ·{' '}
                          {new Date(order.createdAt).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}
                        </span>
                      </p>
                      <ul className="mt-1 text-sm text-foreground/75">
                        {order.items.map((item, index) => (
                          <li key={index}>
                            {item.quantity} × {item.title}
                          </li>
                        ))}
                      </ul>
                    </div>
                    <span className={`label-mono-sm shrink-0 px-2 py-1 ${order.status === 'cancelled' ? TONE_CLASS.wait : TONE_CLASS[status.tone]}`}>
                      {order.status === 'cancelled' ? 'Cancelled' : status.label}
                    </span>
                  </div>

                  <p className="mt-2 text-sm tabular-nums text-foreground/75">
                    Paid {money(order.total, order.currency)}
                    {order.shipping > 0 && ` (incl. ${money(order.shipping, order.currency)} shipping)`}
                    {order.printfulCost !== null && ` · Printful charged ${money(order.printfulCost, order.currency)}`}
                    {order.profit !== null && (
                      <span className="font-semibold text-foreground"> · Profit {money(order.profit, order.currency)}</span>
                    )}
                  </p>

                  {order.trackingNumber && (
                    <p className="mt-1 text-sm text-foreground/75">
                      {order.trackingCarrier} {order.trackingNumber}
                      {order.trackingUrl && (
                        <a href={order.trackingUrl} target="_blank" rel="noopener noreferrer" className="ml-2 text-primary underline">
                          Track
                        </a>
                      )}
                    </p>
                  )}
                  {order.printfulError && <p className="mt-2 text-sm text-primary">{order.printfulError}</p>}
                  {order.adminNotes && <p className="mt-2 text-sm text-primary">{order.adminNotes}</p>}

                  <div className="mt-3 flex flex-wrap gap-2">
                    {order.canSubmit && order.status !== 'cancelled' && (
                      <Button
                        size="sm"
                        disabled={busy === `submit-${order.id}` || !data.printfulConnected}
                        onClick={() =>
                          act(
                            `submit-${order.id}`,
                            () => api.authPost(`/admin/merch/orders/${order.id}/submit`, {}),
                            'Sent to Printful.'
                          )
                        }
                      >
                        {busy === `submit-${order.id}` && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
                        Send to Printful
                      </Button>
                    )}
                    {!order.canSubmit && order.printfulStatus !== 'submitting' && (
                      <Button
                        size="sm"
                        variant="outline"
                        disabled={busy === `refresh-${order.id}`}
                        onClick={() =>
                          act(
                            `refresh-${order.id}`,
                            () => api.authPost(`/admin/merch/orders/${order.id}/refresh`, {}),
                            'Up to date with Printful.'
                          )
                        }
                      >
                        Check Printful
                      </Button>
                    )}
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </section>
    </div>
  );
}
