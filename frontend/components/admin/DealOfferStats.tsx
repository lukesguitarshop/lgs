'use client';

import { useEffect, useMemo, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { ArrowLeft, ChevronLeft, ChevronRight, ExternalLink, Flame, Loader2, Target } from 'lucide-react';
import { api, getDealOfferStats } from '@/lib/api';
import type { FinanceSummary } from '@/lib/types/finance-summary';
import {
  buildSeries, clipToOfferLog, offerInsights, periodCounts, planOffers,
  type Granularity, type OfferRow, type OfferStatsData, type PeriodCounts,
} from '@/lib/offer-stats';
import { formatPrice, formatDate, ghostBtn, inputClass, ViewTabs } from './deal-finder-shared';

const OFFER_COLOR = '#6E0114';
const BOUGHT_COLOR = '#047857';
const TARGET_KEY = 'offerStatsTargetProfit';

const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

const dayKey = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
const whole = (n: number) => Math.ceil(n - 1e-9).toLocaleString();
const rate = (n: number) => (n >= 10 ? Math.round(n).toLocaleString() : n.toFixed(1));
const percent = (n: number) => `${(n * 100).toFixed(n < 0.1 ? 1 : 0)}%`;

/** Net profit per guitar across everything in the finance records with a profit on it. */
function averageProfit(summary: FinanceSummary | null): number | null {
  if (!summary) return null;
  const count = summary.monthlyBreakdown.reduce((sum, m) => sum + m.count, 0);
  if (count === 0) return null;
  const net = summary.monthlyBreakdown.reduce((sum, m) => sum + m.profit - m.expenses, 0);
  return net / count;
}

export function DealOfferStats() {
  const [data, setData] = useState<OfferStatsData | null>(null);
  const [summary, setSummary] = useState<FinanceSummary | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [granularity, setGranularity] = useState<Granularity>('day');

  useEffect(() => {
    // Guitars listed before the offer log began are left out of everything on the page
    getDealOfferStats()
      .then(stats => setData(clipToOfferLog(stats)))
      .catch(err => setError(err instanceof Error ? err.message : 'Failed to load offer stats'));
    // The planner still works without it; the profit box just starts empty
    api.authGet<FinanceSummary>('/admin/finance-summary').then(setSummary).catch(() => {});
  }, []);

  const computed = useMemo(() => {
    if (!data) return null;
    const now = new Date();
    const offerTimes = data.offers.map(o => new Date(o.at).getTime());
    const boughtTimes = data.bought.map(b => new Date(b.at).getTime());
    return {
      now,
      offerTimes,
      boughtTimes,
      offers: periodCounts(offerTimes, now),
      bought: periodCounts(boughtTimes, now),
      insights: offerInsights(data, now),
    };
  }, [data]);

  const series = useMemo(
    () => (computed ? buildSeries(computed.offerTimes, computed.boughtTimes, granularity, computed.now) : []),
    [computed, granularity],
  );

  return (
    <section className="border border-foreground/15 bg-background">
      <div className="border-t-4 border-b border-t-primary border-b-foreground/15 px-4 pt-5 pb-4 sm:px-6">
        <div className="flex flex-wrap items-end justify-between gap-4">
          <div className="min-w-0">
            <p className="label-mono text-primary">Deal finder · Reverb offers</p>
            <h1 className="font-heading mt-1.5 text-[34px] leading-none text-foreground uppercase sm:text-[42px]">
              Offer Stats
            </h1>
            {computed?.insights.firstOfferAt != null && (
              <p className="mt-2 font-mono text-xs text-muted-foreground">
                Offers logged since {new Date(computed.insights.firstOfferAt).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}
              </p>
            )}
          </div>
          <Link href="/deal-finder" className={ghostBtn}>
            <ArrowLeft className="h-3.5 w-3.5" />
            Back to deals
          </Link>
        </div>
      </div>

      {error && (
        <div className="m-4 border-l-4 border-primary bg-primary/5 px-3 py-2.5 text-sm text-primary sm:m-6">
          <strong>Couldn&apos;t load offer stats:</strong> {error}
        </div>
      )}
      {!data && !error && (
        <div className="flex items-center justify-center gap-2 py-24 text-sm text-muted-foreground">
          <Loader2 className="h-4 w-4 animate-spin" /> Loading offers…
        </div>
      )}

      {data && computed && (
        <>
          <PeriodBand title="Offers sent" counts={computed.offers} />
          <PeriodBand title="Guitars bought" hint="counted when listed in the shop, since the first logged offer" counts={computed.bought} color={BOUGHT_COLOR} />

          <div className="space-y-8 px-4 py-6 sm:px-6">
            {data.offers.length === 0 ? (
              <p className="border border-foreground/15 bg-foreground/[0.03] p-4 text-sm text-foreground/80">
                No offers sent from the deal finder yet. Send one from a deal card and it shows up here.
              </p>
            ) : (
              <>
                <HitRate insights={computed.insights} totalOffers={data.offers.length} />

                <Planner
                  measuredHitRate={computed.insights.hitRate}
                  measuredProfit={averageProfit(summary)}
                  currentPerYear={computed.insights.perYear}
                />

                <Block title="Offers over time">
                  <div className="flex flex-wrap items-center justify-between gap-3">
                    <ViewTabs
                      tabs={[
                        { value: 'day', label: 'Daily' },
                        { value: 'week', label: 'Weekly' },
                        { value: 'month', label: 'Monthly' },
                        { value: 'year', label: 'Yearly' },
                      ] as const}
                      active={granularity}
                      onSelect={setGranularity}
                    />
                    <div className="flex items-center gap-4 font-mono text-xs text-foreground/80">
                      <Legend color={OFFER_COLOR} label="Offers sent" />
                      <Legend color={BOUGHT_COLOR} label="Guitars bought" />
                    </div>
                  </div>
                  <div className="mt-4">
                    <ResponsiveContainer width="100%" height={300}>
                      <BarChart data={series} margin={{ top: 4, right: 4, bottom: 0, left: -16 }} barGap={2}>
                        <CartesianGrid vertical={false} stroke="#e5e7eb" />
                        <XAxis dataKey="label" tick={{ fontSize: 12, fill: '#6b7280' }} tickLine={false} axisLine={{ stroke: '#d1d5db' }} minTickGap={24} />
                        <YAxis allowDecimals={false} tick={{ fontSize: 12, fill: '#6b7280' }} tickLine={false} axisLine={false} />
                        <Tooltip
                          cursor={{ fill: 'rgba(2, 14, 28, 0.06)' }}
                          labelFormatter={label => (granularity === 'week' ? `Week of ${label}` : String(label))}
                          contentStyle={{ backgroundColor: '#FFFFF3', border: '1px solid #e5e7eb', borderRadius: 0 }}
                          labelStyle={{ color: '#020E1C', fontWeight: 600 }}
                          itemStyle={{ color: '#020E1C' }}
                        />
                        <Bar dataKey="offers" name="Offers sent" fill={OFFER_COLOR} maxBarSize={28} />
                        <Bar dataKey="bought" name="Guitars bought" fill={BOUGHT_COLOR} maxBarSize={28} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                </Block>

                <Block title="Average pace" hint={`over the ${Math.round(computed.insights.spanDays)} days since the first logged offer`}>
                  <div className="grid grid-cols-2 border border-foreground/15 sm:grid-cols-4">
                    <Figure value={rate(computed.insights.perDay)} label="Offers per day" />
                    <Figure value={rate(computed.insights.perWeek)} label="Offers per week" />
                    <Figure value={rate(computed.insights.perMonth)} label="Offers per month" />
                    <Figure value={rate(computed.insights.perYear)} label="Offers per year, at this pace" />
                  </div>
                </Block>

                <Calendar offers={data.offers} bought={data.bought} now={computed.now} />

                <YearHeatmap offerTimes={computed.offerTimes} now={computed.now} />

                <Block title="How you offer">
                  <div className="grid grid-cols-2 border border-foreground/15 sm:grid-cols-4">
                    <Figure
                      value={computed.insights.avgOffAsking != null ? percent(computed.insights.avgOffAsking) : '—'}
                      label="Average under asking"
                    />
                    <Figure
                      value={computed.insights.avgUnderMedian != null ? percent(computed.insights.avgUnderMedian) : '—'}
                      label="Average under sold median"
                    />
                    <Figure value={computed.insights.avgOffer != null ? formatPrice(computed.insights.avgOffer) : '—'} label="Average offer" />
                    <Figure value={formatPrice(computed.insights.totalOffered)} label="Total offered" />
                    <Figure
                      value={<span className="inline-flex items-center gap-1.5">{computed.insights.currentStreak}{computed.insights.currentStreak > 1 && <Flame className="h-5 w-5 text-primary" aria-hidden />}</span>}
                      label="Day streak now"
                    />
                    <Figure value={computed.insights.longestStreak} label="Longest day streak" />
                    <Figure value={computed.insights.activeDays} label="Days with an offer" />
                    <Figure
                      value={computed.insights.busiestDay?.count ?? '—'}
                      label={computed.insights.busiestDay
                        ? `Busiest day · ${new Date(computed.insights.busiestDay.start).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}`
                        : 'Busiest day'}
                    />
                  </div>
                </Block>

                <div className="grid gap-8 lg:grid-cols-2">
                  <Block title="By day of week">
                    <MiniBars values={computed.insights.byWeekday} labels={WEEKDAYS} />
                  </Block>
                  <Block title="By hour of day">
                    <MiniBars
                      values={computed.insights.byHour}
                      labels={computed.insights.byHour.map((_, h) => (h % 6 === 0 ? `${h % 12 || 12}${h < 12 ? 'a' : 'p'}` : ''))}
                      titles={computed.insights.byHour.map((_, h) => `${h % 12 || 12}${h < 12 ? 'am' : 'pm'}`)}
                    />
                  </Block>
                </div>

                <div className="grid gap-8 lg:grid-cols-2">
                  {computed.insights.topMakes.length > 0 && (
                    <Block title="Brands you offer on most">
                      <ol className="divide-y divide-foreground/10 border-y border-foreground/15">
                        {computed.insights.topMakes.map(m => (
                          <li key={m.make} className="flex items-center gap-3 py-2 text-sm">
                            <span className="w-28 flex-shrink-0 truncate text-foreground">{m.make}</span>
                            <span className="h-2 flex-1 bg-foreground/5">
                              <span className="block h-full" style={{ width: `${(m.count / computed.insights.topMakes[0].count) * 100}%`, backgroundColor: OFFER_COLOR }} />
                            </span>
                            <span className="w-8 text-right font-mono text-xs tabular-nums text-foreground/80">{m.count}</span>
                          </li>
                        ))}
                      </ol>
                    </Block>
                  )}
                  <Block title="Latest offers">
                    <OfferList offers={[...data.offers].reverse().slice(0, 8)} />
                  </Block>
                </div>
              </>
            )}
          </div>
        </>
      )}
    </section>
  );
}

function Block({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) {
  return (
    <div>
      <div className="mb-3 flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <h2 className="label-mono text-foreground">{title}</h2>
        {hint && <span className="font-mono text-xs text-muted-foreground">{hint}</span>}
      </div>
      {children}
    </div>
  );
}

function Legend({ color, label }: { color: string; label: string }) {
  return (
    <span className="inline-flex items-center gap-1.5">
      <span className="h-2.5 w-2.5" style={{ backgroundColor: color }} aria-hidden />
      {label}
    </span>
  );
}

function Figure({ value, label }: { value: ReactNode; label: string }) {
  return (
    <div className="-mr-px -mb-px flex min-h-[84px] flex-col justify-end border-r border-b border-foreground/15 px-4 py-3">
      <span className="font-heading block text-[26px] leading-none tabular-nums text-foreground sm:text-[30px]">{value}</span>
      <span className="label-mono-sm mt-2 block text-muted-foreground">{label}</span>
    </div>
  );
}

function PeriodBand({ title, hint, counts, color }: { title: string; hint?: string; counts: PeriodCounts; color?: string }) {
  const cells: [number, string][] = [
    [counts.today, 'Today'],
    [counts.week, 'This week'],
    [counts.month, 'This month'],
    [counts.year, 'This year'],
    [counts.total, 'All time'],
  ];
  return (
    <div className="border-b border-foreground/15">
      <p className="label-mono-sm flex flex-wrap items-baseline gap-x-2 px-4 pt-3 text-foreground sm:px-6">
        <span className="inline-flex items-center gap-1.5">
          <span className="h-2 w-2" style={{ backgroundColor: color ?? OFFER_COLOR }} aria-hidden />
          {title}
        </span>
        {hint && <span className="text-muted-foreground normal-case tracking-normal">{hint}</span>}
      </p>
      <div className="grid grid-cols-3 sm:grid-cols-5">
        {cells.map(([value, label]) => (
          <div key={label} className="px-4 pt-2 pb-3.5 sm:px-6">
            <span className="font-heading block text-[30px] leading-none tabular-nums text-foreground sm:text-[36px]">
              {value.toLocaleString()}
            </span>
            <span className="label-mono-sm mt-1.5 block text-muted-foreground">{label}</span>
          </div>
        ))}
      </div>
    </div>
  );
}

function HitRate({ insights, totalOffers }: { insights: ReturnType<typeof offerInsights>; totalOffers: number }) {
  const { hitRate, boughtSinceFirstOffer } = insights;
  return (
    <div className="border border-foreground/15 border-l-4 border-l-primary p-4 sm:p-5">
      <p className="label-mono flex items-center gap-2 text-primary"><Target className="h-3.5 w-3.5" /> Hit rate</p>
      <div className="mt-2 flex flex-wrap items-end gap-x-8 gap-y-3">
        <span className="font-heading text-[52px] leading-none tabular-nums text-foreground sm:text-[64px]">
          {hitRate != null ? percent(hitRate) : '—'}
        </span>
        <div className="pb-1 text-sm text-foreground/80">
          <p>
            <strong className="text-foreground">{boughtSinceFirstOffer.toLocaleString()}</strong> guitars listed from{' '}
            <strong className="text-foreground">{totalOffers.toLocaleString()}</strong> offers sent
          </p>
          <p className="mt-0.5 font-mono text-xs text-muted-foreground">
            {hitRate != null && hitRate > 0
              ? `About ${rate(1 / hitRate)} offers for every guitar you end up listing`
              : 'No guitar listed since the first logged offer yet'}
          </p>
        </div>
      </div>
    </div>
  );
}

function Planner({ measuredHitRate, measuredProfit, currentPerYear }: {
  measuredHitRate: number | null;
  measuredProfit: number | null;
  currentPerYear: number;
}) {
  // Only ever rendered after the admin check, so this first runs in the browser
  const [target, setTarget] = useState(() => {
    try {
      return localStorage.getItem(TARGET_KEY) ?? '';
    } catch {
      return '';
    }
  });
  // Empty means "use the measured figure", so both keep following the data until overridden
  const [profitInput, setProfitInput] = useState('');
  const [hitInput, setHitInput] = useState('');

  const changeTarget = (value: string) => {
    setTarget(value);
    try {
      localStorage.setItem(TARGET_KEY, value);
    } catch {
      // Not persisted; still applies for this visit
    }
  };

  const profit = profitInput !== '' ? parseFloat(profitInput) : measuredProfit ?? NaN;
  const hitRate = hitInput !== '' ? parseFloat(hitInput) / 100 : measuredHitRate ?? NaN;
  const plan = planOffers(parseFloat(target), profit, hitRate);
  const onPace = Number.isFinite(profit) && Number.isFinite(hitRate) ? currentPerYear * hitRate * profit : null;

  const field = 'block';
  const label = 'label-mono-sm mb-1.5 block text-foreground/80';

  return (
    <Block title="Offer planner" hint="how many offers it takes to make a year's profit">
      <div className="border border-foreground/15 p-4 sm:p-5">
        <div className="grid gap-4 sm:grid-cols-3">
          <div className={field}>
            <label htmlFor="plan-target" className={label}>Profit you want per year ($)</label>
            <input id="plan-target" type="number" min="0" step="1000" inputMode="decimal" placeholder="50000"
              value={target} onChange={e => changeTarget(e.target.value)} className={`${inputClass} tabular-nums`} />
          </div>
          <div className={field}>
            <label htmlFor="plan-profit" className={label}>Average profit per guitar ($)</label>
            <input id="plan-profit" type="number" min="0" step="10" inputMode="decimal"
              placeholder={measuredProfit != null ? String(Math.round(measuredProfit)) : 'Enter a figure'}
              value={profitInput} onChange={e => setProfitInput(e.target.value)} className={`${inputClass} tabular-nums`} />
            <p className="mt-1 font-mono text-[11px] text-muted-foreground">
              {measuredProfit != null ? `${formatPrice(measuredProfit)} in your finance records, after expenses` : 'No profit recorded in finances yet'}
            </p>
          </div>
          <div className={field}>
            <label htmlFor="plan-hit" className={label}>Hit rate (%)</label>
            <input id="plan-hit" type="number" min="0" max="100" step="0.5" inputMode="decimal"
              placeholder={measuredHitRate != null ? (measuredHitRate * 100).toFixed(1) : 'Enter a rate'}
              value={hitInput} onChange={e => setHitInput(e.target.value)} className={`${inputClass} tabular-nums`} />
            <p className="mt-1 font-mono text-[11px] text-muted-foreground">
              {measuredHitRate != null ? `${percent(measuredHitRate)} measured from your offers` : 'Not measured yet'}
            </p>
          </div>
        </div>

        {plan ? (
          <>
            <div className="mt-5 grid grid-cols-2 border border-foreground/15 sm:grid-cols-5">
              <Figure value={whole(plan.guitars)} label="Guitars to buy" />
              <Figure value={<span className="text-primary">{whole(plan.offersPerYear)}</span>} label="Offers per year" />
              <Figure value={whole(plan.offersPerMonth)} label="Offers per month" />
              <Figure value={whole(plan.offersPerWeek)} label="Offers per week" />
              <Figure value={rate(plan.offersPerDay)} label="Offers per day" />
            </div>
            <p className="mt-3 text-sm text-foreground/80">
              At your current pace of <strong className="text-foreground">{rate(currentPerYear)}</strong> offers a year you&apos;re sending{' '}
              <strong className="text-foreground">{percent(currentPerYear / plan.offersPerYear)}</strong> of what this target needs
              {onPace != null && <>, on track for about <strong className="text-foreground">{formatPrice(onPace)}</strong> a year</>}.
            </p>
          </>
        ) : (
          <p className="mt-4 text-sm text-muted-foreground">
            {target === '' ? 'Enter the profit you want to make in a year.' : 'Needs a profit per guitar and a hit rate above zero.'}
          </p>
        )}
      </div>
    </Block>
  );
}

function Calendar({ offers, bought, now }: { offers: OfferRow[]; bought: OfferStatsData['bought']; now: Date }) {
  const [month, setMonth] = useState(() => new Date(now.getFullYear(), now.getMonth(), 1));
  const [selected, setSelected] = useState<number | null>(null);

  const { offersByDay, boughtByDay, peak } = useMemo(() => {
    const offersByDay = new Map<number, OfferRow[]>();
    for (const o of offers) {
      const key = dayKey(new Date(o.at));
      offersByDay.set(key, [...(offersByDay.get(key) ?? []), o]);
    }
    const boughtByDay = new Map<number, string[]>();
    for (const b of bought) {
      const key = dayKey(new Date(b.at));
      boughtByDay.set(key, [...(boughtByDay.get(key) ?? []), b.title]);
    }
    const peak = Math.max(1, ...[...offersByDay.values()].map(list => list.length));
    return { offersByDay, boughtByDay, peak };
  }, [offers, bought]);

  const days: (Date | null)[] = [];
  for (let i = 0; i < month.getDay(); i++) days.push(null);
  for (let d = new Date(month); d.getMonth() === month.getMonth(); d = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1)) days.push(d);

  const today = dayKey(now);
  const isCurrentMonth = month.getFullYear() === now.getFullYear() && month.getMonth() === now.getMonth();
  const monthOffers = days.reduce((sum, d) => sum + (d ? offersByDay.get(d.getTime())?.length ?? 0 : 0), 0);
  const monthBought = days.reduce((sum, d) => sum + (d ? boughtByDay.get(d.getTime())?.length ?? 0 : 0), 0);
  const shift = (by: number) => {
    setMonth(m => new Date(m.getFullYear(), m.getMonth() + by, 1));
    setSelected(null);
  };

  const selectedOffers = selected != null ? offersByDay.get(selected) ?? [] : [];
  const selectedBought = selected != null ? boughtByDay.get(selected) ?? [] : [];

  return (
    <Block title="Calendar" hint={`${monthOffers} offers · ${monthBought} guitars bought this month`}>
      <div className="border border-foreground/15">
        <div className="flex items-center justify-between border-b border-foreground/15 px-3 py-2">
          <button onClick={() => shift(-1)} className={ghostBtn} aria-label="Previous month"><ChevronLeft className="h-3.5 w-3.5" /></button>
          <span className="font-heading text-[20px] uppercase text-foreground">
            {month.toLocaleDateString('en-US', { month: 'long', year: 'numeric' })}
          </span>
          <button onClick={() => shift(1)} disabled={isCurrentMonth} className={ghostBtn} aria-label="Next month"><ChevronRight className="h-3.5 w-3.5" /></button>
        </div>
        <div className="grid grid-cols-7 border-b border-foreground/15">
          {WEEKDAYS.map(d => <span key={d} className="label-mono-sm py-1.5 text-center text-muted-foreground">{d}</span>)}
        </div>
        <div className="grid grid-cols-7">
          {days.map((d, i) => {
            if (!d) return <span key={`pad-${i}`} className="min-h-[64px] border-r border-b border-foreground/10 bg-foreground/[0.02] sm:min-h-[76px]" />;
            const key = d.getTime();
            const count = offersByDay.get(key)?.length ?? 0;
            const boughtCount = boughtByDay.get(key)?.length ?? 0;
            const future = key > today;
            const has = count > 0 || boughtCount > 0;
            return (
              <button
                key={key}
                onClick={() => setSelected(selected === key ? null : key)}
                disabled={!has}
                aria-pressed={selected === key}
                aria-label={`${d.toLocaleDateString('en-US', { month: 'long', day: 'numeric' })}: ${count} offers, ${boughtCount} guitars bought`}
                className={`relative flex min-h-[64px] flex-col items-start border-r border-b border-foreground/10 p-1.5 text-left sm:min-h-[76px] sm:p-2 ${has ? 'cursor-pointer hover:outline hover:outline-1 hover:-outline-offset-1 hover:outline-foreground' : ''} ${selected === key ? 'outline outline-2 -outline-offset-2 outline-foreground' : ''} focus-visible:outline focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring`}
                style={count > 0 ? { backgroundColor: `rgba(110, 1, 20, ${0.08 + 0.3 * (count / peak)})` } : undefined}
              >
                <span className={`font-mono text-[11px] tabular-nums ${key === today ? 'bg-foreground px-1 text-background' : future ? 'text-foreground/30' : 'text-foreground/70'}`}>
                  {d.getDate()}
                </span>
                {count > 0 && <span className="font-heading mt-auto text-[20px] leading-none tabular-nums text-foreground sm:text-[24px]">{count}</span>}
                {boughtCount > 0 && (
                  <span className="absolute top-1.5 right-1.5 px-1 font-mono text-[10px] leading-4 text-white" style={{ backgroundColor: BOUGHT_COLOR }}>
                    +{boughtCount}
                  </span>
                )}
              </button>
            );
          })}
        </div>
        <div className="flex flex-wrap items-center gap-4 px-3 py-2 font-mono text-[11px] text-foreground/80">
          <Legend color="rgba(110, 1, 20, 0.38)" label="Offers sent that day" />
          <Legend color={BOUGHT_COLOR} label="Guitars bought (listed)" />
        </div>
      </div>

      {selected != null && (
        <div className="mt-3 border border-foreground/15 p-3 sm:p-4">
          <p className="label-mono-sm text-foreground">
            {new Date(selected).toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric', year: 'numeric' })}
          </p>
          {selectedBought.length > 0 && (
            <ul className="mt-2 space-y-1 text-sm">
              {selectedBought.map((title, i) => (
                <li key={i} className="flex items-baseline gap-2">
                  <span className="label-mono-sm flex-shrink-0" style={{ color: BOUGHT_COLOR }}>Listed</span>
                  <span className="text-foreground">{title}</span>
                </li>
              ))}
            </ul>
          )}
          {selectedOffers.length > 0 && <div className="mt-2"><OfferList offers={selectedOffers} /></div>}
        </div>
      )}
    </Block>
  );
}

/** The last year of offers as a grid of days, one column per week. */
function YearHeatmap({ offerTimes, now }: { offerTimes: number[]; now: Date }) {
  const { weeks, peak } = useMemo(() => {
    const counts = new Map<number, number>();
    for (const t of offerTimes) {
      const key = dayKey(new Date(t));
      counts.set(key, (counts.get(key) ?? 0) + 1);
    }
    const today = dayKey(now);
    // 53 columns ending with this week
    const start = new Date(now.getFullYear(), now.getMonth(), now.getDate() - now.getDay() - 52 * 7);
    const weeks: { date: Date; count: number; future: boolean }[][] = [];
    for (let w = 0; w < 53; w++) {
      const week = [];
      for (let d = 0; d < 7; d++) {
        const date = new Date(start.getFullYear(), start.getMonth(), start.getDate() + w * 7 + d);
        week.push({ date, count: counts.get(date.getTime()) ?? 0, future: date.getTime() > today });
      }
      weeks.push(week);
    }
    return { weeks, peak: Math.max(1, ...counts.values()) };
  }, [offerTimes, now]);

  return (
    <Block title="The last year" hint="darker means more offers that day">
      <div className="overflow-x-auto border border-foreground/15 p-3">
        <div className="flex gap-[3px]" style={{ minWidth: 53 * 14 }}>
          {weeks.map((week, w) => {
            const first = week[0].date;
            const showMonth = first.getDate() <= 7;
            return (
              <div key={w} className="flex flex-1 flex-col gap-[3px]">
                <span className="h-3 font-mono text-[9px] leading-3 whitespace-nowrap text-muted-foreground">
                  {showMonth ? first.toLocaleDateString('en-US', { month: 'short' }) : ''}
                </span>
                {week.map(day => (
                  <span
                    key={day.date.getTime()}
                    title={day.future ? undefined : `${day.date.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}: ${day.count} offer${day.count === 1 ? '' : 's'}`}
                    className={`aspect-square w-full ${day.future ? 'opacity-0' : ''}`}
                    style={{ backgroundColor: day.count > 0 ? `rgba(110, 1, 20, ${0.25 + 0.75 * (day.count / peak)})` : 'rgba(2, 14, 28, 0.06)' }}
                  />
                ))}
              </div>
            );
          })}
        </div>
      </div>
    </Block>
  );
}

function MiniBars({ values, labels, titles }: { values: number[]; labels: string[]; titles?: string[] }) {
  const peak = Math.max(1, ...values);
  return (
    <div className="border border-foreground/15 px-3 pt-3 pb-2">
      <div className="flex h-28 items-end gap-[3px]">
        {values.map((value, i) => (
          <div key={i} className="flex h-full flex-1 flex-col justify-end" title={`${titles?.[i] ?? labels[i]}: ${value} offer${value === 1 ? '' : 's'}`}>
            {values.length <= 7 && value > 0 && <span className="mb-1 text-center font-mono text-[10px] tabular-nums text-foreground/80">{value}</span>}
            <span className="block w-full" style={{ height: `${(value / peak) * 100}%`, minHeight: value > 0 ? 2 : 0, backgroundColor: OFFER_COLOR }} />
          </div>
        ))}
      </div>
      <div className="mt-1.5 flex gap-[3px] border-t border-foreground/15 pt-1">
        {labels.map((label, i) => (
          <span key={i} className="flex-1 overflow-visible text-center font-mono text-[10px] whitespace-nowrap text-muted-foreground">{label}</span>
        ))}
      </div>
    </div>
  );
}

function OfferList({ offers }: { offers: OfferRow[] }) {
  return (
    <ul className="divide-y divide-foreground/10 border-y border-foreground/15">
      {offers.map((o, i) => (
        <li key={`${o.at}-${i}`} className="flex items-center gap-3 py-2 text-sm">
          <div className="min-w-0 flex-1">
            <p className="truncate text-foreground">{o.title}</p>
            <p className="font-mono text-[11px] text-muted-foreground">
              {formatDate(o.at)} · asking {formatPrice(o.asking, o.currency)}
              {o.asking > 0 && <> · {percent((o.asking - o.offered) / o.asking)} under</>}
            </p>
          </div>
          <span className="flex-shrink-0 font-mono text-sm font-semibold tabular-nums text-foreground">{formatPrice(o.offered, o.currency)}</span>
          {o.link && (
            <a href={o.link} target="_blank" rel="noopener noreferrer" className="flex-shrink-0 text-muted-foreground hover:text-foreground" aria-label={`Open ${o.title} on Reverb`}>
              <ExternalLink className="h-3.5 w-3.5" />
            </a>
          )}
        </li>
      ))}
    </ul>
  );
}
