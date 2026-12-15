'use client';

import { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Loader2, LogIn, ShoppingCart } from 'lucide-react';
import { api, ApiError } from '@/lib/api';
import { Button } from '@/components/ui/button';
import { StateBlock } from '@/components/ui/state-block';
import { StickyBar } from '@/components/ui/sticky-bar';
import ShippingAddressModal from '@/components/checkout/ShippingAddressModal';
import { useAuth } from '@/contexts/AuthContext';
import type { ShippingAddress } from '@/lib/auth';
import { trackBeginCheckout } from '@/lib/analytics';
import {
  deliveryEstimate,
  getMerchCart,
  merchSubtotal,
  type MerchCartItem,
  type MerchQuote,
} from '@/lib/merch';

function formatExact(amount: number, currency: string = 'USD'): string {
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: currency || 'USD',
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount);
}

const row = 'flex items-baseline justify-between gap-3 text-[15px] leading-[1.4]';

/**
 * Checkout for merch only. Guitars have their own checkout (store credit, PayPal).
 * Merch ships free to US addresses and at the printer's rate elsewhere, so the total is
 * not known until the address is, and is always priced by the server.
 */
export default function MerchCheckoutPage() {
  const { user, isAuthenticated, isLoading: authLoading, setShowLoginModal, setShowRegisterModal } = useAuth();
  const [items, setItems] = useState<MerchCartItem[]>([]);
  const [loaded, setLoaded] = useState(false);
  const [address, setAddress] = useState<ShippingAddress | null>(null);
  const [addressModalOpen, setAddressModalOpen] = useState(false);
  const [quote, setQuote] = useState<MerchQuote | null>(null);
  const [quoting, setQuoting] = useState(false);
  const [quoteError, setQuoteError] = useState<string | null>(null);
  const [paying, setPaying] = useState(false);
  const [payError, setPayError] = useState<string | null>(null);

  useEffect(() => {
    const sync = () => setItems(getMerchCart());
    sync();
    setLoaded(true);
    window.addEventListener('cartUpdated', sync);
    return () => window.removeEventListener('cartUpdated', sync);
  }, []);

  // The address saved on the account, the same one the guitar checkout uses.
  useEffect(() => {
    if (!isAuthenticated || !user?.shippingAddress) return;
    const saved = user.shippingAddress;
    setAddress({
      fullName: saved.fullName || user.fullName || '',
      line1: saved.line1 || '',
      line2: saved.line2 || '',
      city: saved.city || '',
      state: saved.state || '',
      postalCode: saved.postalCode || '',
      country: saved.country || '',
    });
  }, [isAuthenticated, user]);

  const hasAddress = !!(
    address &&
    address.fullName &&
    address.line1 &&
    address.city &&
    address.postalCode &&
    address.country
  );

  const request = useMemo(
    () => ({
      items: items.map((item) => ({ variantId: item.variantId, quantity: item.quantity })),
      shippingAddress: address,
    }),
    [items, address]
  );

  // Price the cart for this address whenever either changes. The quote, not the cart in
  // this browser, is what the summary shows: prices may have changed since it was filled.
  useEffect(() => {
    if (!isAuthenticated || !hasAddress || items.length === 0) {
      setQuote(null);
      setQuoteError(null);
      return;
    }

    let cancelled = false;
    setQuoting(true);
    setQuoteError(null);
    api
      .authPost<MerchQuote>('/merch/checkout/quote', request)
      .then((result) => {
        if (!cancelled) setQuote(result);
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setQuote(null);
        setQuoteError(
          err instanceof ApiError && err.status === 400
            ? err.message
            : "We couldn't work out shipping just now. Please try again in a moment."
        );
      })
      .finally(() => {
        if (!cancelled) setQuoting(false);
      });

    return () => {
      cancelled = true;
    };
  }, [isAuthenticated, hasAddress, items.length, request]);

  const pay = async () => {
    if (!quote || paying) return;
    setPaying(true);
    setPayError(null);
    trackBeginCheckout(quote.total, quote.currency);
    sessionStorage.setItem('checkout_total', JSON.stringify({ total: quote.total, currency: quote.currency }));

    try {
      const response = await api.authPost<{ sessionUrl: string }>('/merch/checkout', request);
      window.location.assign(response.sessionUrl);
    } catch (err) {
      setPayError(
        err instanceof ApiError && err.status === 400
          ? err.message
          : "We couldn't start the payment. Please try again."
      );
      setPaying(false);
    }
  };

  if (!loaded || authLoading) {
    return (
      <div className="flex min-h-[400px] items-center justify-center">
        <Loader2 className="h-8 w-8 animate-spin text-foreground/50" />
      </div>
    );
  }

  if (items.length === 0) {
    return (
      <div className="mx-auto max-w-2xl md:px-4 md:py-16 md:text-center">
        <ShoppingCart className="mx-auto mb-6 hidden h-24 w-24 text-foreground/15 md:block" />
        <h1 className="mobile-h1 text-2xl font-bold text-foreground md:mb-4">No merch in your cart</h1>
        <p className="mt-3 text-base text-foreground/70 md:mt-0 md:mb-8">
          Add a shirt or a sweatshirt and it will show up here.
        </p>
        <Link
          href="/merch"
          className="font-btn mt-6 flex h-12 w-full items-center justify-center bg-primary px-8 text-[13px] text-primary-foreground transition-colors hover:bg-primary/90 md:mt-0 md:inline-flex md:w-auto"
        >
          Shop merch
        </Link>
      </div>
    );
  }

  if (!isAuthenticated) {
    return (
      <div className="mx-auto max-w-2xl md:px-4 md:py-16 md:text-center">
        <LogIn className="mx-auto mb-6 hidden h-24 w-24 text-foreground/15 md:block" />
        <h1 className="mobile-h1 text-2xl font-bold text-foreground md:mb-4">Sign In Required</h1>
        <p className="mt-3 text-base text-foreground/70 md:mt-0 md:mb-8">
          Please sign in or create an account to check out. It is how we send your tracking number.
        </p>
        <div className="mt-6 grid gap-2 md:mt-0 md:flex md:flex-row md:justify-center md:gap-4">
          <Button
            onClick={() => setShowLoginModal(true)}
            className="w-full bg-primary px-8 py-4 text-[13px] font-semibold text-primary-foreground hover:bg-primary/90 md:w-auto md:text-sm"
          >
            Sign In
          </Button>
          <Button
            onClick={() => setShowRegisterModal(true)}
            variant="outline"
            className="w-full px-8 py-4 text-[13px] font-semibold md:w-auto md:text-sm"
          >
            Create Account
          </Button>
        </div>
        <Link href="/cart" className="mt-6 inline-flex items-center text-sm text-primary md:mt-8">
          <ArrowLeft className="mr-2 h-4 w-4" />
          Back to cart
        </Link>
      </div>
    );
  }

  const currency = quote?.currency ?? items[0].currency;
  const subtotal = quote?.subtotal ?? merchSubtotal(items);
  const estimate = quote ? deliveryEstimate(quote.minDeliveryDays, quote.maxDeliveryDays) : null;
  const canPay = !!quote && !quoting && !paying;
  const payLabel = paying ? 'Processing…' : quote ? `Pay ${formatExact(quote.total, currency)}` : 'Pay';

  return (
    <div className="mx-auto max-w-4xl">
      <Link href="/cart" className="inline-flex items-center gap-2 text-sm text-foreground/65 hover:text-primary">
        <ArrowLeft className="h-4 w-4" />
        Back to cart
      </Link>
      <h1 className="mt-4 font-heading text-[30px] leading-[0.98] text-foreground md:text-4xl">Merch checkout</h1>

      <div className="mt-6 grid gap-8 lg:grid-cols-3">
        <div className="space-y-8 lg:col-span-2">
          <section>
            <p className="label-mono mb-3 text-primary">Ship to</p>
            {hasAddress && address ? (
              <>
                <address className="border border-foreground/35 px-3.5 py-3 text-base not-italic leading-[1.5] text-foreground">
                  <p className="font-semibold">{address.fullName}</p>
                  <p>{address.line1}</p>
                  {address.line2 && <p>{address.line2}</p>}
                  <p>
                    {address.city}
                    {address.state ? `, ${address.state}` : ''} {address.postalCode}
                  </p>
                  <p>{address.country}</p>
                </address>
                <button
                  type="button"
                  onClick={() => setAddressModalOpen(true)}
                  className="font-btn mt-2 flex h-12 w-full cursor-pointer items-center justify-center border border-foreground text-[13px] text-foreground transition-colors hover:bg-foreground hover:text-background md:w-auto md:px-8"
                >
                  Edit address
                </button>
              </>
            ) : (
              <>
                <StateBlock variant="warning">
                  Add a shipping address to continue.
                </StateBlock>
                <button
                  type="button"
                  onClick={() => setAddressModalOpen(true)}
                  className="font-btn mt-2 flex h-12 w-full cursor-pointer items-center justify-center bg-foreground text-[13px] text-background transition-colors hover:bg-foreground/90 md:w-auto md:px-8"
                >
                  Add shipping address
                </button>
              </>
            )}
          </section>

          <section>
            <p className="label-mono mb-3 text-primary">Your order</p>
            <ul>
              {items.map((item) => {
                const priced = quote?.lines.find((line) => line.variantId === item.variantId);
                return (
                  <li
                    key={item.variantId}
                    className="grid grid-cols-[64px_1fr_auto] items-center gap-3.5 border-t border-foreground/15 py-3"
                  >
                    <div className="photo-panel relative aspect-square overflow-hidden border border-foreground/15">
                      {item.image && (
                        // eslint-disable-next-line @next/next/no-img-element
                        <img src={item.image} alt="" className="absolute inset-0 h-full w-full object-cover" />
                      )}
                    </div>
                    <div className="min-w-0">
                      <p className="text-[15px] font-semibold leading-[1.3] text-foreground">{item.name}</p>
                      <p className="label-mono-sm mt-1 text-foreground/60">
                        {[item.label, `Qty ${item.quantity}`].filter(Boolean).join(' · ')}
                      </p>
                    </div>
                    <p className="text-[15px] font-semibold tabular-nums text-foreground">
                      {formatExact(priced?.lineTotal ?? item.price * item.quantity, currency)}
                    </p>
                  </li>
                );
              })}
            </ul>
          </section>
        </div>

        <aside className="lg:col-span-1">
          <div className="border border-foreground/20 px-[18px] py-4 lg:sticky lg:top-[calc(var(--header-h)+16px)]">
            <div className={row}>
              <span className="text-foreground/65">Subtotal</span>
              <span className="tabular-nums">{formatExact(subtotal, currency)}</span>
            </div>
            <div className={`${row} mt-2`}>
              <span className="text-foreground/65">Shipping</span>
              <span className="tabular-nums">
                {quoting ? (
                  <Loader2 className="inline h-4 w-4 animate-spin text-foreground/50" aria-label="Working out shipping" />
                ) : quote ? (
                  quote.shipping > 0 ? (
                    formatExact(quote.shipping, currency)
                  ) : (
                    <span className="label-mono text-primary">Free</span>
                  )
                ) : (
                  <span className="text-foreground/50">{hasAddress ? '—' : 'Add an address'}</span>
                )}
              </span>
            </div>
            {estimate && (
              <p className="mt-1 text-right text-[13px] text-foreground/55">Arrives in about {estimate}</p>
            )}
            <div className="mt-3 flex items-baseline justify-between gap-3 border-t border-foreground/15 pt-3 text-lg font-semibold text-foreground">
              <span>Total</span>
              <span className="tabular-nums">{quote ? formatExact(quote.total, currency) : '—'}</span>
            </div>

            {(quoteError || payError) && (
              <StateBlock variant="error" className="mt-4">
                {payError ?? quoteError}
              </StateBlock>
            )}

            <button
              type="button"
              onClick={pay}
              disabled={!canPay}
              className="font-btn mt-4 hidden h-12 w-full cursor-pointer items-center justify-center gap-2 bg-primary text-[13px] text-primary-foreground transition-colors hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-50 md:flex"
            >
              {paying && <Loader2 className="h-4 w-4 animate-spin" />}
              {payLabel}
            </button>
            <p className="mt-4 text-[13px] leading-[1.5] text-foreground/60">
              Card payment, secured by Stripe. Printed to order and shipped from the printer.
            </p>
          </div>
        </aside>
      </div>

      <StickyBar className="grid grid-cols-[auto_1fr] gap-3">
        <div>
          <p className="label-mono-sm text-foreground/55">Total</p>
          <p className="mt-0.5 font-heading text-[22px] leading-none text-foreground tabular-nums">
            {quote ? formatExact(quote.total, currency) : '—'}
          </p>
        </div>
        <button
          type="button"
          onClick={pay}
          disabled={!canPay}
          className="font-btn flex h-12 cursor-pointer items-center justify-center gap-2 bg-primary text-[13px] text-primary-foreground transition-colors hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-50"
        >
          {paying && <Loader2 className="h-4 w-4 animate-spin" />}
          {payLabel}
        </button>
      </StickyBar>

      <ShippingAddressModal
        isOpen={addressModalOpen}
        onClose={() => setAddressModalOpen(false)}
        initialAddress={address}
        onSave={(saved) => setAddress(saved)}
      />
    </div>
  );
}
