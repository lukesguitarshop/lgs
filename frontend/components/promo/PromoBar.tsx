'use client';

import { useEffect, useState } from 'react';
import { usePathname } from 'next/navigation';
import { useAuth } from '@/contexts/AuthContext';
import { isAdminRoute, isSellerRoute } from '@/lib/admin-nav';
import { api } from '@/lib/api';
import { promoEndLabel, type Promo } from '@/lib/promo';

/**
 * "Your 20% off ends Jan 1", above the header for a signed-in customer who has not used
 * the offer yet. Hidden at checkout, where the discount itself is on the page; coming
 * back from checkout asks the API again, so it goes away once the code is spent.
 */
export default function PromoBar() {
  const { user, isAuthenticated, isAdmin, isLoading } = useAuth();
  const pathname = usePathname();
  const [promo, setPromo] = useState<{ userId: string; offer: Promo | null } | null>(null);

  const userId = !isLoading && isAuthenticated && !isAdmin ? user?.id : undefined;
  const hiddenHere = pathname.startsWith('/checkout') || isAdminRoute(pathname) || isSellerRoute(pathname);

  useEffect(() => {
    if (!userId || hiddenHere) return;
    let cancelled = false;
    api
      .authGet<Promo | null>('/promo')
      .then((offer) => {
        if (!cancelled) setPromo({ userId, offer });
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [userId, hiddenHere]);

  const offer = promo && promo.userId === userId ? promo.offer : null;
  if (!userId || hiddenHere || !offer?.code) return null;

  return (
    <p className="bg-foreground px-4 py-2.5 text-center text-[14px] leading-[1.35] text-background">
      <strong className="font-semibold">
        Your {offer.percentOff}% off ends {promoEndLabel(offer.lastDay, 'short')}.
      </strong>{' '}
      Your first guitar{offer.maxAmountOff != null && <>, up to ${offer.maxAmountOff} off</>}. Applied at checkout.
    </p>
  );
}
