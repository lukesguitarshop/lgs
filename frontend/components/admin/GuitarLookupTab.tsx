'use client';

import { useEffect, useRef, useState } from 'react';
import { ArrowLeft, Guitar, Loader2, RefreshCw, Search, Trash2 } from 'lucide-react';
import { useToast } from '@/components/ui/toast';
import {
  deleteSavedGuitar,
  getGuitarLookupPrice,
  getSavedGuitars,
  saveGuitar,
  searchGuitars,
  updateSavedGuitar,
} from '@/lib/api';
import {
  BUY_TAX_RATE, MIN_PROFIT, SELL_FEE_RATE, SELL_SHIPPING, TARGET_PROFIT,
  flipProfit, listPriceFor, suggestOffer,
} from '@/lib/offer';
import type { GuitarLookupResult, SavedGuitar } from '@/lib/types/guitar-lookup';
import type { TradeInSoldPrice } from '@/lib/types/trade-in';
import { formatPrice, ghostBtn, inputClass } from './deal-finder-shared';
import { SoldHistory, SoldPriceLine } from './SoldHistory';
import type { PriceMark, SoldPricedDeal } from './SoldHistory';

// Look up any guitar on Reverb: its sold median, what to offer for one, and a saved record
// of what one was bought for and what to list it at.

const pct = (rate: number) => `${+(rate * 100).toFixed(2)}%`;
const messageOf = (err: unknown, fallback: string) => (err as { message?: string })?.message || fallback;

/** An empty box is "not filled in"; anything that isn't a price of zero or more is invalid. */
const parsePrice = (text: string): { value: number | null; valid: boolean } => {
  if (text.trim() === '') return { value: null, valid: true };
  const value = Number(text);
  return Number.isFinite(value) && value >= 0 && value <= 1_000_000 ? { value, valid: true } : { value: null, valid: false };
};

/** Profit from selling at the list price, after Reverb fees and shipping. */
const resaleProfit = (boughtFor: number, listAt: number) => flipProfit({ price: boughtFor, median: listAt, taxRate: 0 });

const profitText = (profit: number) => `${formatPrice(Math.abs(Math.round(profit)))} ${profit >= 0 ? 'profit' : 'loss'}`;

interface Selection {
  /** New for every guitar opened, so its panel starts fresh. */
  key: number;
  productId: string;
  title: string;
  imageUrl?: string | null;
  saved?: SavedGuitar;
}

export function GuitarLookupTab() {
  const { showToast } = useToast();
  const [query, setQuery] = useState('');
  const [searched, setSearched] = useState('');
  const [results, setResults] = useState<GuitarLookupResult[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [searchError, setSearchError] = useState<string | null>(null);
  const [selection, setSelection] = useState<Selection | null>(null);
  const [saved, setSaved] = useState<SavedGuitar[] | null>(null);
  const [savedError, setSavedError] = useState<string | null>(null);
  const [savedAttempt, setSavedAttempt] = useState(0);

  // Only the latest search may fill the list
  const latestSearch = useRef(0);
  const nextKey = useRef(0);

  useEffect(() => {
    let cancelled = false;
    getSavedGuitars()
      .then(list => {
        if (cancelled) return;
        setSaved(list);
        setSavedError(null);
      })
      .catch(err => { if (!cancelled) setSavedError(messageOf(err, 'Failed to load your saved guitars')); });
    return () => { cancelled = true; };
  }, [savedAttempt]);

  const runSearch = async () => {
    const text = query.trim();
    if (text.length < 2) return;
    const id = ++latestSearch.current;
    setSelection(null);
    setSearching(true);
    setSearchError(null);
    try {
      const found = await searchGuitars(text);
      if (id !== latestSearch.current) return;
      setResults(found);
      setSearched(text);
    } catch (err) {
      if (id !== latestSearch.current) return;
      setResults(null);
      setSearchError(messageOf(err, 'The search failed'));
    } finally {
      if (id === latestSearch.current) setSearching(false);
    }
  };

  const open = (guitar: Omit<Selection, 'key'>) => setSelection({ ...guitar, key: ++nextKey.current });

  const handleSaved = (guitar: SavedGuitar) => {
    setSaved(list => list?.some(g => g.id === guitar.id)
      ? list.map(g => (g.id === guitar.id ? guitar : g))
      : [guitar, ...(list ?? [])]);
    setSelection(s => s && { ...s, saved: guitar });
  };

  const handleRemove = async (guitar: SavedGuitar) => {
    if (!window.confirm(`Remove ${guitar.title} from your saved guitars?`)) return;
    try {
      await deleteSavedGuitar(guitar.id);
      setSaved(list => list?.filter(g => g.id !== guitar.id) ?? null);
      showToast('Removed from your saved guitars', 'success', 2500);
    } catch (err) {
      showToast(messageOf(err, 'Failed to remove it'), 'error');
    }
  };

  return (
    <div className="space-y-8">
      <section aria-label="Look up a guitar">
        <h2 className="text-xl font-semibold text-foreground">Guitar Lookup</h2>
        <p className="mt-1 text-sm text-muted-foreground">What any guitar sells for on Reverb, and what to offer for one.</p>
        <form
          role="search"
          onSubmit={e => { e.preventDefault(); void runSearch(); }}
          className="mt-4 flex gap-2"
        >
          <input
            type="search"
            value={query}
            onChange={e => setQuery(e.target.value)}
            maxLength={120}
            placeholder="1996 Gibson Les Paul Studio"
            aria-label="Brand, model and year"
            className={`${inputClass} min-w-0 flex-1`}
          />
          <button
            type="submit"
            disabled={searching || query.trim().length < 2}
            className="font-btn inline-flex h-10 flex-shrink-0 cursor-pointer items-center gap-1.5 bg-foreground px-4 text-[11px] text-background transition-colors hover:bg-foreground/85 disabled:cursor-not-allowed disabled:opacity-50 focus-visible:ring-1 focus-visible:ring-ring focus-visible:outline-none"
          >
            {searching ? <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden /> : <Search className="h-3.5 w-3.5" aria-hidden />}
            Look up
          </button>
        </form>
        {searchError && <p role="alert" className="mt-3 text-[13px] text-primary">{searchError}</p>}
      </section>

      {selection ? (
        <GuitarPanel
          key={selection.key}
          guitar={selection}
          backLabel={results && !searching ? 'Back to results' : 'Back'}
          onBack={() => setSelection(null)}
          onSaved={handleSaved}
        />
      ) : (
        <>
          {results && (
            <section aria-label="Search results" className={searching ? 'opacity-50' : undefined}>
              {results.length === 0 ? (
                <p className="text-sm text-muted-foreground">
                  Nothing on Reverb matches &ldquo;{searched}&rdquo;. Try just the brand and model.
                </p>
              ) : (
                <>
                  <h3 className="label-mono-sm mb-2 text-muted-foreground">Pick the one that matches</h3>
                  <ul className="border-t border-foreground/15">
                    {results.map(r => (
                      <li key={r.productId} className="border-b border-foreground/15">
                        <button
                          onClick={() => open(r)}
                          className="flex w-full cursor-pointer items-center gap-3 py-2 pr-2 text-left transition-colors hover:bg-foreground/[0.03] focus-visible:ring-1 focus-visible:ring-ring focus-visible:outline-none"
                        >
                          <Thumb url={r.imageUrl} />
                          <span className="min-w-0 flex-1 text-[14px] font-medium text-foreground">{r.title}</span>
                          {r.usedLowPrice != null && (
                            <span className="flex-shrink-0 text-right text-[13px] text-muted-foreground tabular-nums">
                              used from {formatPrice(r.usedLowPrice)}
                            </span>
                          )}
                        </button>
                      </li>
                    ))}
                  </ul>
                </>
              )}
            </section>
          )}

          <section aria-label="Saved guitars">
            <h3 className="font-semibold text-foreground">Saved guitars</h3>
            {savedError ? (
              <div className="mt-3 flex flex-wrap items-center gap-3">
                <p className="text-[13px] text-primary">{savedError}</p>
                <button onClick={() => setSavedAttempt(a => a + 1)} className={ghostBtn}>
                  <RefreshCw className="h-3.5 w-3.5" aria-hidden />
                  Retry
                </button>
              </div>
            ) : !saved ? (
              <Loader2 className="mt-3 h-4 w-4 animate-spin text-muted-foreground" aria-label="Loading saved guitars" />
            ) : saved.length === 0 ? (
              <p className="mt-1 text-sm text-muted-foreground">
                Look up a guitar, fill in what you bought it for and what to list it at, then save it here.
              </p>
            ) : (
              <ul className="mt-3 border-t border-foreground/15">
                {saved.map(g => (
                  <li key={g.id} className="flex items-center border-b border-foreground/15">
                    <button
                      onClick={() => open({ productId: g.productId, title: g.title, imageUrl: g.imageUrl, saved: g })}
                      className="flex min-w-0 flex-1 cursor-pointer items-center gap-3 py-2 pr-2 text-left transition-colors hover:bg-foreground/[0.03] focus-visible:ring-1 focus-visible:ring-ring focus-visible:outline-none"
                    >
                      <Thumb url={g.imageUrl} />
                      <span className="min-w-0 flex-1 sm:flex sm:items-center sm:gap-4">
                        <span className="block min-w-0 flex-1 text-[14px] font-medium text-foreground">
                          {g.title}
                          <span className="block text-[12px] font-normal text-muted-foreground">
                            Saved {new Date(g.createdAt).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}
                          </span>
                        </span>
                        <span className="mt-1.5 grid grid-cols-2 gap-x-4 gap-y-1 sm:mt-0 sm:w-[400px] sm:grid-cols-4">
                          <Figure label="Median" value={g.soldMedian} />
                          <Figure label="Bought for" value={g.boughtFor} />
                          <Figure label="List at" value={g.listAt} />
                          <Figure
                            label="Profit"
                            value={g.boughtFor != null && g.listAt ? resaleProfit(g.boughtFor, g.listAt) : null}
                          />
                        </span>
                      </span>
                    </button>
                    <button
                      onClick={() => void handleRemove(g)}
                      aria-label={`Remove ${g.title}`}
                      className="flex h-11 w-11 flex-shrink-0 cursor-pointer items-center justify-center text-muted-foreground transition-colors hover:text-primary focus-visible:ring-1 focus-visible:ring-ring focus-visible:outline-none"
                    >
                      <Trash2 className="h-4 w-4" aria-hidden />
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </section>
        </>
      )}
    </div>
  );
}

function Thumb({ url }: { url?: string | null }) {
  return (
    <span className="photo-panel flex h-14 w-14 flex-shrink-0 items-center justify-center overflow-hidden">
      {url ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img src={url} alt="" loading="lazy" className="h-full w-full object-cover" />
      ) : (
        <Guitar className="h-5 w-5 text-muted-foreground" aria-hidden />
      )}
    </span>
  );
}

function Figure({ label, value }: { label: string; value?: number | null }) {
  return (
    <span className="block">
      <span className="label-mono-sm block text-muted-foreground">{label}</span>
      <span className={`block text-[14px] tabular-nums ${value != null && value < 0 ? 'text-primary' : 'text-foreground'}`}>
        {value != null ? formatPrice(value) : '-'}
      </span>
    </span>
  );
}

/** One guitar: its sold price, what to offer, and what it was bought for and lists at. */
function GuitarPanel({ guitar, backLabel, onBack, onSaved }: {
  guitar: Selection;
  backLabel: string;
  onBack: () => void;
  onSaved: (guitar: SavedGuitar) => void;
}) {
  const { showToast } = useToast();
  const { productId, saved } = guitar;
  const [price, setPrice] = useState<TradeInSoldPrice | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const [boughtFor, setBoughtFor] = useState(saved?.boughtFor != null ? String(saved.boughtFor) : '');
  const [listAt, setListAt] = useState(saved?.listAt != null ? String(saved.listAt) : '');
  const [saving, setSaving] = useState(false);

  const isNew = useRef(!saved);
  useEffect(() => {
    let cancelled = false;
    getGuitarLookupPrice(productId)
      .then(res => {
        if (cancelled) return;
        setPrice(res);
        // A trusted median is where to start the list price, unless one was already typed
        if (isNew.current && res.priceReliable && res.soldMedian != null)
          setListAt(text => text || String(Math.round(res.soldMedian!)));
      })
      .catch(err => { if (!cancelled) setError(messageOf(err, 'Failed to load sold prices')); });
    return () => { cancelled = true; };
  }, [productId, attempt]);

  const median = price?.soldMedian ?? null;
  const bought = parsePrice(boughtFor);
  const list = parsePrice(listAt);
  const online = median != null ? suggestOffer({ price: 0, median }) : null;

  const save = async () => {
    setSaving(true);
    const prices = { boughtFor: bought.value, listAt: list.value };
    try {
      onSaved(saved
        ? await updateSavedGuitar(saved.id, prices)
        : await saveGuitar({ productId, imageUrl: guitar.imageUrl, ...prices }));
      showToast(saved ? 'Changes saved' : 'Saved to your guitars', 'success', 2500);
    } catch (err) {
      showToast(messageOf(err, 'Failed to save'), 'error');
    } finally {
      setSaving(false);
    }
  };

  const deal: SoldPricedDeal = {
    price: 0,
    currency: 'USD',
    productId,
    productTitle: price?.productTitle ?? undefined,
    productUrl: price?.productUrl ?? undefined,
    soldMedian: median ?? undefined,
    soldSaleCount: price?.soldSaleCount ?? undefined,
    soldWindowMonths: price?.soldWindowMonths ?? undefined,
    priceReliable: price?.priceReliable ?? false,
    unreliableReason: price?.unreliableReason ?? undefined,
    priceGuideLow: price?.priceGuideLow ?? undefined,
  };

  const marks: PriceMark[] = [];
  if (list.value) marks.push({ value: list.value, label: `List ${formatPrice(list.value)}`, side: 'above' });
  if (online && online.offer > 0) marks.push({ value: online.offer, label: `Offer ${formatPrice(online.offer)}`, side: 'below' });

  const profit = bought.value != null && list.value ? resaleProfit(bought.value, list.value) : null;

  return (
    <section aria-label={guitar.title}>
      <button onClick={onBack} className={ghostBtn}>
        <ArrowLeft className="h-3.5 w-3.5" aria-hidden />
        {backLabel}
      </button>

      <div className="mt-4 border border-foreground/15 bg-background p-4">
        <div className="flex items-start gap-3">
          <Thumb url={guitar.imageUrl} />
          <div className="min-w-0 flex-1">
            <h3 className="font-semibold text-foreground">{guitar.title}</h3>
            {price && <SoldPriceLine deal={deal} />}
          </div>
        </div>

        {error ? (
          <div className="mt-4 flex flex-wrap items-center gap-3">
            <p className="text-[13px] text-primary">{error}</p>
            <button onClick={() => { setError(null); setAttempt(a => a + 1); }} className={ghostBtn}>
              <RefreshCw className="h-3.5 w-3.5" aria-hidden />
              Retry
            </button>
          </div>
        ) : !price ? (
          <div className="flex items-center gap-2 py-6 text-[13px] text-muted-foreground">
            <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Looking up sold prices on Reverb...
          </div>
        ) : median == null ? (
          <p className="mt-4 text-[13px] text-muted-foreground">
            None have sold on Reverb in the last two years, so there is no median to work an offer out from.
          </p>
        ) : (
          <div className="mt-5">
            <h4 className="font-semibold text-foreground">What to offer</h4>
            {!price.priceReliable && (
              <p className="mt-1 text-[13px] text-amber-800">
                {price.unreliableReason === 'stale'
                  ? "Reverb couldn't be reached, so this is worked out from older sales."
                  : `Only ${price.soldSaleCount} ${price.soldSaleCount === 1 ? 'sale' : 'sales'} in two years, so check the sold history before trusting this.`}
              </p>
            )}
            <div className="mt-3 flex flex-wrap gap-x-10 gap-y-4">
              <OfferFigure label="Buying online" median={median} taxRate={BUY_TAX_RATE} />
              <OfferFigure label="Cash in person" median={median} taxRate={0} />
            </div>
            <p className="mt-3 text-[12px] leading-snug text-muted-foreground">
              The offer leaves ${TARGET_PROFIT} profit and the max leaves ${MIN_PROFIT}, selling at the median after {pct(SELL_FEE_RATE)} Reverb
              fees and ${SELL_SHIPPING} shipping. Online allows for {pct(BUY_TAX_RATE)} tax. Subtract any shipping you pay from the offer.
            </p>
          </div>
        )}

        <form
          onSubmit={e => { e.preventDefault(); void save(); }}
          className="mt-6 border-t border-foreground/15 pt-4"
        >
          <h4 className="font-semibold text-foreground">Your numbers</h4>
          <div className="mt-3 grid grid-cols-2 items-end gap-3 sm:max-w-md">
            <PriceInput id="lookup-bought-for" label="Bought for $" value={boughtFor} onChange={setBoughtFor} invalid={!bought.valid} />
            <PriceInput
              id="lookup-list-at"
              label="List at $"
              value={listAt}
              onChange={setListAt}
              invalid={!list.valid}
              placeholder={median != null ? String(Math.round(median)) : undefined}
            />
          </div>
          <p className="mt-1.5 text-[12px] text-muted-foreground">Bought for is everything you paid, with tax and shipping.</p>

          {profit != null && (
            <p className={`font-heading mt-4 text-[26px] leading-none tabular-nums ${profit < 0 ? 'text-primary' : 'text-foreground'}`}>
              {profitText(profit)}
            </p>
          )}
          {bought.value != null && (
            <p className="mt-2 text-[13px] text-foreground/70 tabular-nums">
              List at {formatPrice(listPriceFor(bought.value, TARGET_PROFIT))} to make ${TARGET_PROFIT}, or{' '}
              {formatPrice(listPriceFor(bought.value, 0))} to break even, after Reverb fees and shipping.
            </p>
          )}

          <button
            type="submit"
            disabled={saving || !price || !bought.valid || !list.valid}
            className="font-btn mt-4 inline-flex h-10 cursor-pointer items-center gap-1.5 bg-foreground px-4 text-[11px] text-background transition-colors hover:bg-foreground/85 disabled:cursor-not-allowed disabled:opacity-50 focus-visible:ring-1 focus-visible:ring-ring focus-visible:outline-none"
          >
            {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden />}
            {saved ? 'Save changes' : 'Save guitar'}
          </button>
        </form>

        {price && (
          <div className="mt-6">
            <SoldHistory deal={deal} marks={marks} defaultOpen />
          </div>
        )}
      </div>
    </section>
  );
}

function OfferFigure({ label, median, taxRate }: { label: string; median: number; taxRate: number }) {
  const s = suggestOffer({ price: 0, median, taxRate });
  if (!s) return null;
  return (
    <div>
      <p className="label-mono-sm text-muted-foreground">{label}</p>
      {s.offer > 0 ? (
        <>
          <p className="font-heading mt-1 text-[30px] leading-none tabular-nums text-foreground">{formatPrice(s.offer)}</p>
          <p className="mt-1 text-[13px] tabular-nums text-foreground/70">max {formatPrice(s.maxOffer)}</p>
        </>
      ) : (
        <p className="mt-1 text-[13px] text-muted-foreground">No price leaves ${TARGET_PROFIT} profit</p>
      )}
    </div>
  );
}

function PriceInput({ id, label, value, onChange, invalid, placeholder }: {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  invalid: boolean;
  placeholder?: string;
}) {
  return (
    <div>
      <label htmlFor={id} className="label-mono-sm mb-1.5 block text-muted-foreground">{label}</label>
      <input
        id={id}
        type="number"
        min="0"
        step="any"
        inputMode="decimal"
        value={value}
        onChange={e => onChange(e.target.value)}
        placeholder={placeholder}
        aria-invalid={invalid}
        className={`${inputClass} ${invalid ? 'border-primary' : ''}`}
      />
    </div>
  );
}
