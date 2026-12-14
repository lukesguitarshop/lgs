'use client';

import Link from 'next/link';
import { Minus, Plus, X } from 'lucide-react';
import {
  MAX_MERCH_QUANTITY,
  countMerchItems,
  formatMerchPrice,
  merchSubtotal,
  removeFromMerchCart,
  setMerchQuantity,
  type MerchCartItem,
} from '@/lib/merch';
import { cn } from '@/lib/utils';

const stepButton =
  'flex h-10 w-10 cursor-pointer items-center justify-center text-foreground disabled:cursor-not-allowed disabled:opacity-35 focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring';

/**
 * The merch half of the cart page. Merch is checked out on its own (it charges shipping
 * and ships from the printer), so it gets its own lines, its own subtotal and its own
 * checkout button rather than being folded into the guitar total.
 */
export default function MerchCartSection({
  items,
  alongsideGuitars,
}: {
  items: MerchCartItem[];
  /** True when the cart also holds guitars, which changes the heading and the explanation. */
  alongsideGuitars: boolean;
}) {
  if (items.length === 0) return null;

  const currency = items[0].currency;
  const count = countMerchItems(items);
  const subtotal = merchSubtotal(items);

  return (
    <section aria-labelledby="merch-cart-heading" className="mx-auto max-w-4xl">
      <div className="flex items-baseline justify-between gap-3">
        <h2 id="merch-cart-heading" className="font-heading text-[26px] leading-none text-foreground md:text-3xl">
          Merch
        </h2>
        <p className="label-mono text-foreground/55">
          {count} {count === 1 ? 'item' : 'items'}
        </p>
      </div>
      {alongsideGuitars && (
        <p className="mt-2 text-sm leading-[1.5] text-foreground/65">
          Merch is printed to order and ships from the printer, so it is paid for separately from
          the guitars above.
        </p>
      )}

      <ul className="mt-4">
        {items.map((item) => (
          <li
            key={item.variantId}
            className="grid grid-cols-[80px_1fr] gap-3.5 border-t border-foreground/15 py-4 md:grid-cols-[96px_1fr]"
          >
            <Link
              href={`/merch/${item.productId}`}
              className="photo-panel relative aspect-square overflow-hidden border border-foreground/15"
            >
              {item.image && (
                // eslint-disable-next-line @next/next/no-img-element
                <img src={item.image} alt={item.name} className="absolute inset-0 h-full w-full object-cover" />
              )}
            </Link>
            <div className="min-w-0">
              <div className="flex justify-between gap-2.5">
                <div className="min-w-0">
                  <Link
                    href={`/merch/${item.productId}`}
                    className="text-[15px] font-semibold leading-[1.3] text-pretty text-foreground hover:text-primary"
                  >
                    {item.name}
                  </Link>
                  {item.label && <p className="label-mono-sm mt-1.5 text-foreground/60">{item.label}</p>}
                </div>
                <button
                  type="button"
                  onClick={() => removeFromMerchCart(item.variantId)}
                  aria-label={`Remove ${item.name}${item.label ? `, ${item.label}` : ''}`}
                  className="-mt-2.5 -mr-2.5 flex h-11 w-11 shrink-0 cursor-pointer items-center justify-center text-foreground/50 transition-colors hover:text-primary focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring"
                >
                  <X className="h-5 w-5" />
                </button>
              </div>
              <div className="mt-3 flex items-center justify-between gap-3">
                <div className="inline-flex items-center border border-foreground/25">
                  <button
                    type="button"
                    aria-label="One fewer"
                    disabled={item.quantity <= 1}
                    onClick={() => setMerchQuantity(item.variantId, item.quantity - 1)}
                    className={stepButton}
                  >
                    <Minus className="h-4 w-4" />
                  </button>
                  <span className="w-8 text-center text-[15px] font-semibold tabular-nums">{item.quantity}</span>
                  <button
                    type="button"
                    aria-label="One more"
                    disabled={item.quantity >= MAX_MERCH_QUANTITY}
                    onClick={() => setMerchQuantity(item.variantId, item.quantity + 1)}
                    className={stepButton}
                  >
                    <Plus className="h-4 w-4" />
                  </button>
                </div>
                <p className="font-heading text-[22px] leading-none text-foreground tabular-nums">
                  {formatMerchPrice(item.price * item.quantity, item.currency)}
                </p>
              </div>
            </div>
          </li>
        ))}
      </ul>

      <div className="border-t border-foreground/15 pt-4 md:flex md:items-center md:justify-between md:gap-6">
        <div>
          <div className="flex items-baseline justify-between gap-6 text-[15px] md:justify-start">
            <span className="text-foreground/65">Merch subtotal</span>
            <span className="font-semibold tabular-nums text-foreground">
              {formatMerchPrice(subtotal, currency)}
            </span>
          </div>
          <p className="mt-1 text-[13px] text-foreground/55">Shipping is worked out at checkout.</p>
        </div>
        <Link
          href="/merch/checkout"
          className={cn(
            'font-btn mt-4 flex h-12 w-full items-center justify-center px-8 text-[13px] transition-colors md:mt-0 md:w-auto',
            // With guitars in the cart, their checkout is the page's main action; merch
            // takes the quieter button so there are never two crimson ones to choose from.
            alongsideGuitars
              ? 'border border-foreground text-foreground hover:bg-foreground hover:text-background'
              : 'bg-primary text-primary-foreground hover:bg-primary/90'
          )}
        >
          Checkout merch →
        </Link>
      </div>
    </section>
  );
}
