'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useAuth } from '@/contexts/AuthContext';
import { ADMIN_CLASS, SELLER_CLASS } from '@/lib/adminHint';
import { isSellerRoute } from '@/lib/admin-nav';
import { api } from '@/lib/api';
import { OPEN_PROMO_EVENT, promoEndLabel, type Promo } from '@/lib/promo';

// Enough copies that one group outruns any phone or laptop; `min-w-full` covers the rest.
const REPEATS = [0, 1, 2, 3];

function Group({ solid, outline, hidden }: { solid: string; outline: string; hidden?: boolean }) {
  return (
    <div
      aria-hidden={hidden || undefined}
      className="ship-marquee-group flex min-w-full shrink-0 items-center justify-around"
    >
      {REPEATS.map(i => (
        <span key={i} className="flex shrink-0 items-center">
          <span className="px-5 md:px-8">{solid}</span>
          <span className="text-[0.6em] opacity-70">★</span>
          <span className="ship-marquee-outline px-5 md:px-8">{outline}</span>
          <span className="text-[0.6em] opacity-70">★</span>
        </span>
      ))}
    </div>
  );
}

function Marquee({ solid, outline }: { solid: string; outline: string }) {
  return (
    <div
      aria-hidden
      className="font-heading flex h-full w-full items-center text-[22px] leading-none tracking-[0.03em] whitespace-nowrap md:text-[30px]"
    >
      <Group solid={solid} outline={outline} />
      <Group solid={solid} outline={outline} hidden />
    </div>
  );
}

const BAND =
  'ship-marquee group block h-11 w-full overflow-hidden bg-primary text-primary-foreground md:h-14 cursor-pointer focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-inset focus-visible:ring-ring';

/**
 * The scrolling band above the header. Customers see free shipping; signed-out visitors
 * see the new-customer offer while one is running (a click opens its signup popup) and
 * free shipping the rest of the time. The owner gets the "Signed in as admin" strip in
 * its place.
 */
export default function FreeShippingBanner() {
  const { isAdmin, isSeller, isLoading, isAuthenticated } = useAuth();
  const pathname = usePathname();
  const [promo, setPromo] = useState<Promo | null>(null);
  const signedOut = !isLoading && !isAuthenticated;

  useEffect(() => {
    if (!signedOut) return;
    let cancelled = false;
    api
      .get<Promo | null>('/promo')
      .then((offer) => {
        if (!cancelled) setPromo(offer);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [signedOut]);

  // Once auth has an answer it overrules the pre-paint guess (login, logout, stale hint).
  useEffect(() => {
    if (isLoading) return;
    document.documentElement.classList.toggle(ADMIN_CLASS, isAdmin);
    document.documentElement.classList.toggle(SELLER_CLASS, isSeller);
  }, [isAdmin, isSeller, isLoading]);

  if (isAdmin) return null;

  if (signedOut && promo) {
    const solid = `${promo.percentOff}% off your first guitar`;
    const ends = `Ends ${promoEndLabel(promo.lastDay, 'short')}`;
    const outline = promo.maxAmountOff != null ? `Up to $${promo.maxAmountOff} · ${ends}` : ends;
    return (
      <button
        type="button"
        onClick={() => window.dispatchEvent(new CustomEvent(OPEN_PROMO_EVENT, { detail: promo }))}
        aria-label={`${solid}. ${outline}. Get the code`}
        data-seller-route={isSellerRoute(pathname) ? '' : undefined}
        className={BAND}
      >
        <Marquee solid={solid} outline={outline} />
      </button>
    );
  }

  return (
    <Link
      href="/shop-info?tab=return-policy"
      aria-label="Free shipping on all US orders. Shipping and returns"
      // globals.css drops the band above a guest seller's portal, as it does for the owner.
      data-seller-route={isSellerRoute(pathname) ? '' : undefined}
      className={BAND}
    >
      <Marquee solid="Free shipping on all US orders" outline="Insured · No minimum" />
    </Link>
  );
}
