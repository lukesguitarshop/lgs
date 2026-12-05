'use client';

import { useEffect, useState } from 'react';
import { AlertTriangle, Loader2, RefreshCw } from 'lucide-react';
import { getTradeInSoldPrice, setTradeInProduct } from '@/lib/api';
import type { ProductTarget } from '@/lib/api';
import { MIN_PROFIT, SELL_FEE_RATE, SELL_SHIPPING, TARGET_PROFIT } from '@/lib/offer';
import { unreliableLabel } from '@/lib/sold-history';
import { DEFAULT_CREDIT_BONUS_PERCENT, DEFAULT_LABEL_COST, suggestTradeIn } from '@/lib/trade-in-offer';
import type { TradeInSoldPrice } from '@/lib/types/trade-in';
import { formatPrice, ghostBtn, inputClass } from './deal-finder-shared';
import { SoldHistory, SoldPriceLine } from './SoldHistory';
import type { PriceMark, SoldPricedDeal } from './SoldHistory';

// Reverb sold prices and a suggested cash / store credit offer for one trade-in, on the
// admin trade-in page. The same product match, median and sold-history panel as the deal finder.

const LABEL_KEY = 'lgs:trade-in:label-cost';
const BONUS_KEY = 'lgs:trade-in:credit-bonus';

/** The label cost and credit bonus are the shop's own numbers, so the last ones used come back. */
function stored(key: string, fallback: number) {
  try {
    const value = window.localStorage.getItem(key);
    return value != null && value !== '' && Number(value) >= 0 ? value : String(fallback);
  } catch {
    return String(fallback);
  }
}

function remember(key: string, value: string) {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    // Private mode: the value just doesn't stick
  }
}

/** A trusted median is the resale price to plan on; anything else is left for the admin to type. */
const resaleFrom = (price: TradeInSoldPrice) =>
  price.priceReliable && price.soldMedian != null ? String(Math.round(price.soldMedian)) : '';

const toNumber = (text: string) => (text.trim() === '' ? NaN : Number(text));

export function TradeInPricing({ tradeInId, condition, onUse }: {
  tradeInId: string;
  condition: string;
  /** Copies the suggested offers into the send-offer form. */
  onUse?: (cash: number, credit: number) => void;
}) {
  const [price, setPrice] = useState<TradeInSoldPrice | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [resale, setResale] = useState('');
  const [labelCost, setLabelCost] = useState(() => stored(LABEL_KEY, DEFAULT_LABEL_COST));
  const [bonus, setBonus] = useState(() => stored(BONUS_KEY, DEFAULT_CREDIT_BONUS_PERCENT));

  // Bumped by Retry; the lookup runs once per attempt
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    getTradeInSoldPrice(tradeInId)
      .then(res => {
        if (cancelled) return;
        setPrice(res);
        setResale(resaleFrom(res));
      })
      .catch((err: { message?: string }) => {
        if (!cancelled) setError(err?.message ?? 'Failed to look up sold prices');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => { cancelled = true; };
  }, [tradeInId, attempt]);

  const retry = () => {
    setLoading(true);
    setError(null);
    setAttempt(a => a + 1);
  };

  const handleSetProduct = async (target: ProductTarget) => {
    const res = await setTradeInProduct(tradeInId, target);
    setPrice(res);
    setResale(resaleFrom(res));
  };

  const suggestion = suggestTradeIn({
    resale: toNumber(resale),
    labelCost: toNumber(labelCost),
    creditBonusPercent: toNumber(bonus),
  });

  const deal: SoldPricedDeal = {
    price: 0,
    currency: 'USD',
    condition,
    productId: price?.productId ?? undefined,
    productTitle: price?.productTitle ?? undefined,
    productUrl: price?.productUrl ?? undefined,
    soldMedian: price?.soldMedian ?? undefined,
    soldSaleCount: price?.soldSaleCount ?? undefined,
    soldWindowMonths: price?.soldWindowMonths ?? undefined,
    matchSource: price?.matchSource ?? undefined,
    priceReliable: price?.priceReliable ?? false,
    unreliableReason: price?.unreliableReason ?? undefined,
    priceGuideLow: price?.priceGuideLow ?? undefined,
    priceGuideHigh: price?.priceGuideHigh ?? undefined,
    detectedYear: price?.detectedYear ?? undefined,
    yearSource: price?.yearSource ?? undefined,
  };

  const marks: PriceMark[] = suggestion?.kind === 'offer'
    ? [
        { value: suggestion.credit, label: `Credit ${formatPrice(suggestion.credit)}`, side: 'above' },
        { value: suggestion.cash, label: `Cash ${formatPrice(suggestion.cash)}`, side: 'below' },
      ]
    : [];

  const untrusted = price?.productId && !price.priceReliable;
  const feePercent = +(SELL_FEE_RATE * 100).toFixed(2);

  return (
    <section className="mb-4 border border-foreground/15 bg-background p-4" aria-label="Reverb sold prices and suggested offer">
      <h2 className="font-semibold">Reverb sold prices</h2>

      {loading ? (
        <div className="flex items-center gap-2 py-6 text-[13px] text-muted-foreground">
          <Loader2 className="h-4 w-4 animate-spin" /> Looking up sold prices on Reverb...
        </div>
      ) : error || !price ? (
        <div className="flex flex-wrap items-center gap-3 py-4">
          <p className="text-[13px] text-primary">{error ?? 'Failed to look up sold prices'}</p>
          <button onClick={retry} className={ghostBtn}>
            <RefreshCw className="h-3.5 w-3.5" aria-hidden />
            Retry
          </button>
        </div>
      ) : (
        <>
          <SoldPriceLine deal={deal} />

          {price.lookupError && !price.productId && (
            <div className="mt-2 flex flex-wrap items-center gap-3">
              <p className="text-[13px] text-amber-800">Reverb couldn&apos;t be reached, so this may only need another try.</p>
              <button onClick={retry} className={ghostBtn}>
                <RefreshCw className="h-3.5 w-3.5" aria-hidden />
                Retry
              </button>
            </div>
          )}

          {untrusted && (
            <p className="mt-2 flex items-start gap-1.5 text-[13px] text-amber-800">
              <AlertTriangle className="mt-0.5 h-3.5 w-3.5 flex-shrink-0" aria-hidden />
              <span>
                This sold price isn&apos;t trusted ({unreliableLabel(price.unreliableReason ?? undefined)?.toLowerCase()}), so nothing is suggested from it.
                Check the sold history below, then confirm or fix the product, or type the resale price yourself.
              </span>
            </p>
          )}

          {condition === 'Fair' && (
            <p className="mt-2 flex items-start gap-1.5 text-[13px] text-amber-800">
              <AlertTriangle className="mt-0.5 h-3.5 w-3.5 flex-shrink-0" aria-hidden />
              <span>The customer rated this Fair. The sold prices are Good to Mint guitars, so lower the resale price before offering.</span>
            </p>
          )}

          {/* Inputs */}
          <div className="mt-4 grid grid-cols-3 items-end gap-3">
            <div>
              <label htmlFor="trade-in-resale" className="label-mono-sm mb-1.5 block text-muted-foreground">Resell at $</label>
              <input
                id="trade-in-resale"
                type="number"
                min="0"
                step="1"
                inputMode="decimal"
                value={resale}
                onChange={e => setResale(e.target.value)}
                placeholder={price.soldMedian != null ? String(Math.round(price.soldMedian)) : 'Price'}
                className={inputClass}
              />
            </div>
            <div>
              <label htmlFor="trade-in-label-cost" className="label-mono-sm mb-1.5 block text-muted-foreground">Label $</label>
              <input
                id="trade-in-label-cost"
                type="number"
                min="0"
                step="1"
                inputMode="decimal"
                value={labelCost}
                onChange={e => { setLabelCost(e.target.value); remember(LABEL_KEY, e.target.value); }}
                className={inputClass}
              />
            </div>
            <div>
              <label htmlFor="trade-in-credit-bonus" className="label-mono-sm mb-1.5 block text-muted-foreground">Credit bonus %</label>
              <input
                id="trade-in-credit-bonus"
                type="number"
                min="0"
                step="1"
                inputMode="decimal"
                value={bonus}
                onChange={e => { setBonus(e.target.value); remember(BONUS_KEY, e.target.value); }}
                className={inputClass}
              />
            </div>
          </div>

          {/* Suggestion */}
          {suggestion?.kind === 'offer' ? (
            <div className="mt-4 flex flex-wrap items-end gap-x-8 gap-y-3">
              <div>
                <p className="label-mono-sm text-muted-foreground">Cash offer</p>
                <p className="font-heading mt-1 text-[30px] leading-none tabular-nums text-foreground">{formatPrice(suggestion.cash)}</p>
                <p className="mt-1 text-[13px] tabular-nums text-foreground/70">max {formatPrice(suggestion.maxCash)}</p>
              </div>
              <div>
                <p className="label-mono-sm text-muted-foreground">Store credit offer</p>
                <p className="font-heading mt-1 text-[30px] leading-none tabular-nums text-primary">{formatPrice(suggestion.credit)}</p>
                <p className="mt-1 text-[13px] tabular-nums text-foreground/70">max {formatPrice(suggestion.maxCredit)}</p>
              </div>
              {onUse && (
                <button onClick={() => onUse(suggestion.cash, suggestion.credit)} className={`${ghostBtn} mb-1`}>
                  Use these in the offer
                </button>
              )}
            </div>
          ) : suggestion?.kind === 'none' ? (
            <p className="mt-4 text-[13px] text-muted-foreground">No offer leaves ${TARGET_PROFIT} profit at this resale price.</p>
          ) : (
            <p className="mt-4 text-[13px] text-muted-foreground">
              {resale.trim() === '' ? 'Enter a resale price to get a suggested offer.' : 'Enter valid numbers to get a suggested offer.'}
            </p>
          )}

          {suggestion?.kind === 'offer' && (
            <p className="mt-2 text-[12px] leading-snug text-muted-foreground">
              Resale less {feePercent}% Reverb fees and {formatPrice(SELL_SHIPPING)} shipping, less the label. Cash leaves ${TARGET_PROFIT} profit,
              max leaves ${MIN_PROFIT}. Credit is cash plus the bonus.
            </p>
          )}

          <SoldHistory deal={deal} onSetProduct={handleSetProduct} marks={marks} defaultOpen allowChange />
        </>
      )}
    </section>
  );
}
