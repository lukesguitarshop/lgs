'use client';

import { useEffect, useState, type ReactNode } from 'react';
import Image from 'next/image';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import Link from 'next/link';
import { Check, ChevronDown, Copy, Eye, Loader2 } from 'lucide-react';
import {
  getSourceAnalytics,
  getSourceDetail,
  getViewAnalytics,
  type SourceAnalytics,
  type SourceDetail,
  type SourcePerson,
  type ViewAnalytics,
} from '@/lib/api';
import { formatPrice } from '@/lib/format';
import { getSiteUrl, listingPath } from '@/lib/seo';
import { useCachedState } from '@/lib/admin-cache';

/**
 * The admin Analytics page. Each kind of analytics is one <Section>, fed by its own
 * endpoint under /admin/analytics, so adding one is a new component in the list at the
 * bottom of this file and nothing else here has to change.
 */

const RANGES = [
  { days: 7, label: '7 days' },
  { days: 30, label: '30 days' },
  { days: 90, label: '90 days' },
] as const;

/** Day keys are UTC dates; format them as written rather than shifting to local time. */
function formatDay(day: string, withYear = false): string {
  return new Date(`${day}T00:00:00Z`).toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
    year: withYear ? 'numeric' : undefined,
    timeZone: 'UTC',
  });
}

function Section({ title, hint, actions, children }: {
  title: string;
  hint?: string;
  actions?: ReactNode;
  children: ReactNode;
}) {
  return (
    <section className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 className="text-xl font-semibold text-[#020E1C]">{title}</h2>
          {hint && <p className="mt-1 text-sm text-gray-600">{hint}</p>}
        </div>
        {actions}
      </div>
      {children}
    </section>
  );
}

function StatTile({ label, value, note }: { label: string; value: number; note?: string }) {
  return (
    <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4">
      <p className="text-sm text-gray-600">{label}</p>
      <p className="mt-1 text-2xl font-semibold tabular-nums text-[#020E1C]">{value.toLocaleString()}</p>
      {note && <p className="mt-1 text-xs text-gray-500">{note}</p>}
    </div>
  );
}

function RangePicker({ days, onChange }: { days: number; onChange: (days: number) => void }) {
  return (
    <div className="inline-flex rounded-md border border-gray-300 bg-white p-0.5" role="group" aria-label="Date range">
      {RANGES.map((range) => (
        <button
          key={range.days}
          type="button"
          onClick={() => onChange(range.days)}
          aria-pressed={days === range.days}
          className={`min-h-9 rounded px-3 text-sm font-medium transition-colors ${
            days === range.days ? 'bg-[#020E1C] text-white' : 'text-gray-700 hover:bg-gray-100'
          }`}
        >
          {range.label}
        </button>
      ))}
    </div>
  );
}

function ListingViewsSection() {
  const [days, setDays] = useState<number>(30);
  // The last range loaded is kept across visits, so the tab reopens with its chart drawn.
  const [data, setData] = useCachedState<ViewAnalytics | null>('admin:view-analytics', null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getViewAnalytics(days)
      .then((result) => {
        if (cancelled) return;
        setData(result);
        setError(null);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load view analytics.');
      });
    return () => {
      cancelled = true;
    };
  }, [days, setData]);

  // The response echoes its range, so a mismatch means the new range is still loading.
  const loading = !error && data?.days !== days;
  const rangeLabel = RANGES.find((r) => r.days === days)?.label ?? `${days} days`;

  return (
    <Section
      title="Listing views"
      hint="One view per visitor per guitar per day. Bots and your own visits are left out. Days are UTC."
      actions={
        <RangePicker days={days} onChange={setDays} />
      }
    >
      {error ? (
        <p className="rounded-lg border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</p>
      ) : !data ? (
        <div className="flex justify-center py-16">
          <Loader2 className="h-8 w-8 animate-spin text-[#6E0114]" />
        </div>
      ) : (
        <div className={`space-y-4 transition-opacity ${loading ? 'opacity-60' : ''}`}>
          <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
            <StatTile label="Today" value={data.totals.today} />
            <StatTile label="Last 7 days" value={data.totals.last_7_days} />
            <StatTile
              label={`Last ${rangeLabel}`}
              value={data.totals.in_range}
              note={`${data.totals.listings_viewed.toLocaleString()} guitar${data.totals.listings_viewed === 1 ? '' : 's'} viewed`}
            />
            <StatTile label="All time" value={data.totals.all_time} note="Since view tracking began" />
          </div>

          <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4 sm:p-6">
            <h3 className="mb-4 text-lg font-semibold text-[#020E1C]">Views per day</h3>
            {data.totals.in_range === 0 ? (
              <p className="py-12 text-center text-sm text-gray-500">No views recorded in this range yet.</p>
            ) : (
              <ResponsiveContainer width="100%" height={280}>
                <BarChart data={data.daily} margin={{ top: 4, right: 4, bottom: 0, left: -16 }}>
                  <CartesianGrid vertical={false} stroke="#e5e7eb" />
                  <XAxis
                    dataKey="date"
                    tickFormatter={(day: string) => formatDay(day)}
                    tick={{ fontSize: 12, fill: '#6b7280' }}
                    tickLine={false}
                    axisLine={{ stroke: '#d1d5db' }}
                    minTickGap={24}
                  />
                  <YAxis
                    allowDecimals={false}
                    tick={{ fontSize: 12, fill: '#6b7280' }}
                    tickLine={false}
                    axisLine={false}
                  />
                  <Tooltip
                    cursor={{ fill: 'rgba(2, 14, 28, 0.06)' }}
                    labelFormatter={(day) => formatDay(String(day), true)}
                    formatter={(value: number | undefined) => [(value ?? 0).toLocaleString(), 'Views']}
                    contentStyle={{ backgroundColor: '#FFFFF3', border: '1px solid #e5e7eb', borderRadius: 6 }}
                    labelStyle={{ color: '#020E1C', fontWeight: 600 }}
                    itemStyle={{ color: '#020E1C' }}
                  />
                  <Bar dataKey="views" fill="#6E0114" radius={[4, 4, 0, 0]} maxBarSize={36} />
                </BarChart>
              </ResponsiveContainer>
            )}
          </div>

          <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4 sm:p-6">
            <h3 className="mb-4 text-lg font-semibold text-[#020E1C]">Most viewed, last {rangeLabel}</h3>
            {data.top_listings.length === 0 ? (
              <p className="py-8 text-center text-sm text-gray-500">Nothing viewed in this range yet.</p>
            ) : (
              <ol className="divide-y divide-gray-200">
                {data.top_listings.map((listing, index) => (
                  <li key={listing.id} className="flex items-center gap-3 py-3">
                    <span className="w-5 shrink-0 text-right text-sm tabular-nums text-gray-500">{index + 1}</span>
                    {listing.image ? (
                      <Image
                        src={listing.image}
                        alt=""
                        width={48}
                        height={48}
                        className="h-12 w-12 shrink-0 rounded object-cover"
                      />
                    ) : (
                      <div className="h-12 w-12 shrink-0 rounded bg-gray-200" />
                    )}
                    <div className="min-w-0 flex-1">
                      <a
                        href={listingPath(listing.id, listing.listing_title)}
                        target="_blank"
                        rel="noopener noreferrer"
                        className="line-clamp-2 font-medium text-[#020E1C] hover:text-[#6E0114] hover:underline"
                      >
                        {listing.listing_title}
                      </a>
                      <p className="mt-0.5 text-xs text-gray-500">
                        ${listing.price.toLocaleString()}
                        {listing.disabled && ' · Sold or disabled'}
                        {' · '}
                        {listing.watchers.toLocaleString()} watcher{listing.watchers === 1 ? '' : 's'}
                        {' · '}
                        {listing.all_time_views.toLocaleString()} all time
                      </p>
                    </div>
                    <span className="inline-flex shrink-0 items-center gap-1.5 text-base font-semibold tabular-nums text-[#020E1C]">
                      <Eye className="h-4 w-4 text-gray-400" aria-hidden />
                      {listing.views.toLocaleString()}
                      <span className="sr-only"> views</span>
                    </span>
                  </li>
                ))}
              </ol>
            )}
          </div>
        </div>
      )}
    </Section>
  );
}

/** Names for the source keys the server sends; anything else is shown as it comes. */
const SOURCE_LABELS: Record<string, string> = {
  tiktok: 'TikTok',
  instagram: 'Instagram',
  facebook: 'Facebook',
  youtube: 'YouTube',
  google: 'Google',
  bing: 'Bing',
  duckduckgo: 'DuckDuckGo',
  yahoo: 'Yahoo',
  reverb: 'Reverb',
  reddit: 'Reddit',
  pinterest: 'Pinterest',
  x: 'X (Twitter)',
  email: 'Email',
  direct: 'Direct or unknown',
  everything_else: 'Everything else',
};

/** The links to post, one per platform, so each click says where it came from. */
const BIO_LINKS = [
  { source: 'tiktok', label: 'TikTok' },
  { source: 'instagram', label: 'Instagram' },
  { source: 'facebook', label: 'Facebook' },
  { source: 'youtube', label: 'YouTube' },
] as const;

function BioLink({ label, url }: { label: string; url: string }) {
  const [copied, setCopied] = useState(false);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(url);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    } catch {
      // Clipboard unavailable: the address is on screen to select by hand.
    }
  };

  return (
    <li className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1 py-2">
      <span className="w-20 shrink-0 text-sm font-medium text-[#020E1C]">{label}</span>
      {/* On a phone the address gets its own line, so it is never cut short. */}
      <code className="order-last w-full break-all text-sm text-gray-700 sm:order-none sm:w-auto sm:min-w-0 sm:flex-1">
        {url}
      </code>
      <button
        type="button"
        onClick={copy}
        className="inline-flex min-h-9 shrink-0 items-center gap-1.5 rounded-md border border-gray-300 bg-white px-3 text-sm font-medium text-gray-700 hover:bg-gray-100"
      >
        {copied ? <Check className="h-4 w-4" aria-hidden /> : <Copy className="h-4 w-4" aria-hidden />}
        {copied ? 'Copied' : 'Copy'}
        <span className="sr-only"> {label} link</span>
      </button>
    </li>
  );
}

function plural(count: number, word: string): string {
  return `${count.toLocaleString()} ${word}${count === 1 ? '' : 's'}`;
}

function formatMoment(iso: string): string {
  return new Date(iso).toLocaleString('en-US', {
    month: 'short',
    day: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
  });
}

function PersonLink({ person }: { person: SourcePerson }) {
  return (
    <Link href={`/admin/user/${person.id}`} className="font-medium text-[#6E0114] underline underline-offset-2">
      {person.full_name || person.email || 'Customer'}
    </Link>
  );
}

function DetailList({ title, empty, children }: { title: string; empty: string; children: ReactNode[] }) {
  return (
    <div>
      <h4 className="text-sm font-semibold text-[#020E1C]">{title}</h4>
      {children.length === 0 ? (
        <p className="mt-1 text-sm text-gray-500">{empty}</p>
      ) : (
        <ul className="mt-1 divide-y divide-gray-200 text-sm">{children}</ul>
      )}
    </div>
  );
}

/** What opens under a source: who signed up from it, what they bought, and its recent visits. */
function SourceDetailPanel({ source, days }: { source: string; days: number }) {
  const [detail, setDetail] = useState<SourceDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getSourceDetail(source, days)
      .then((result) => {
        if (cancelled) return;
        setDetail(result);
        setError(null);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load this source.');
      });
    return () => {
      cancelled = true;
    };
  }, [source, days]);

  if (error) {
    return <p className="mt-3 rounded border border-red-200 bg-red-50 p-3 text-sm text-red-700">{error}</p>;
  }
  if (!detail || detail.source !== source || detail.days !== days) {
    return (
      <div className="flex justify-center py-6">
        <Loader2 className="h-6 w-6 animate-spin text-[#6E0114]" />
      </div>
    );
  }

  const name = SOURCE_LABELS[source] ?? source;

  return (
    <div className="mt-3 space-y-5 rounded-md border border-gray-200 bg-white p-4">
      <DetailList title="Accounts created" empty={`Nobody from ${name} has created an account in this range.`}>
        {detail.accounts.map((account) => (
          <li key={account.id} className="flex flex-wrap items-baseline justify-between gap-x-3 py-2">
            <span className="min-w-0">
              <PersonLink person={account} />
              {account.email && <span className="ml-2 break-all text-gray-600">{account.email}</span>}
              {!account.email_verified && <span className="ml-2 text-xs text-gray-500">not verified yet</span>}
            </span>
            <span className="shrink-0 text-xs text-gray-500">{formatMoment(account.created_at)}</span>
          </li>
        ))}
      </DetailList>

      <DetailList title="Orders" empty={`Nobody from ${name} has bought anything in this range.`}>
        {detail.orders.map((order) => (
          <li key={order.id} className="flex flex-wrap items-baseline justify-between gap-x-3 py-2">
            <span className="min-w-0">
              <span className="text-[#020E1C]">{order.items.join(', ') || 'Order'}</span>
              <span className="ml-2 text-gray-600">
                {order.buyer ? <PersonLink person={order.buyer} /> : 'Unknown buyer'}
              </span>
              {order.status !== 'completed' && <span className="ml-2 text-xs text-gray-500">{order.status}</span>}
            </span>
            <span className="shrink-0 tabular-nums">
              <span className="font-semibold text-[#020E1C]">{formatPrice(order.total)}</span>
              <span className="ml-2 text-xs text-gray-500">{formatMoment(order.created_at)}</span>
            </span>
          </li>
        ))}
      </DetailList>

      <DetailList title="Recent visits" empty="No visits with details in this range.">
        {detail.recent_visits.map((visit, index) => (
          <li key={`${visit.at}-${index}`} className="flex items-baseline justify-between gap-3 py-2">
            <span className="min-w-0">
              {visit.user ? <PersonLink person={visit.user} /> : <span className="text-gray-600">Anonymous visitor</span>}
            </span>
            <span className="shrink-0 text-xs text-gray-500">{formatMoment(visit.at)}</span>
          </li>
        ))}
      </DetailList>

      <p className="text-xs text-gray-500">
        A visitor shows a name once they create an account or sign in on the same phone or computer. An order counts
        for {name} when the buyer arrived from it in the 30 days before, or created their account from it. Shows the
        latest 50 visits.
      </p>
    </div>
  );
}

function TrafficSourcesSection() {
  const [days, setDays] = useState<number>(30);
  const [data, setData] = useCachedState<SourceAnalytics | null>('admin:source-analytics', null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    getSourceAnalytics(days)
      .then((result) => {
        if (cancelled) return;
        setData(result);
        setError(null);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load visitor sources.');
      });
    return () => {
      cancelled = true;
    };
  }, [days, setData]);

  const loading = !error && data?.days !== days;
  const rangeLabel = RANGES.find((r) => r.days === days)?.label ?? `${days} days`;
  const largest = data?.sources[0]?.visits ?? 0;
  const [open, setOpen] = useState<string | null>(null);
  const siteUrl = getSiteUrl();

  return (
    <Section
      title="Where visitors come from"
      hint="One visit per visitor per source per day. Bots and your own visits are left out. Days are UTC."
      actions={<RangePicker days={days} onChange={setDays} />}
    >
      {error ? (
        <p className="rounded-lg border border-red-200 bg-red-50 p-4 text-sm text-red-700">{error}</p>
      ) : !data ? (
        <div className="flex justify-center py-16">
          <Loader2 className="h-8 w-8 animate-spin text-[#6E0114]" />
        </div>
      ) : (
        <div className={`space-y-4 transition-opacity ${loading ? 'opacity-60' : ''}`}>
          <div className="grid grid-cols-2 gap-4">
            <StatTile label="Today" value={data.today} />
            <StatTile label={`Last ${rangeLabel}`} value={data.total} />
          </div>

          <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4 sm:p-6">
            <h3 className="mb-4 text-lg font-semibold text-[#020E1C]">Visits by source, last {rangeLabel}</h3>
            {data.sources.length === 0 ? (
              <p className="py-8 text-center text-sm text-gray-500">
                No visits recorded in this range yet. Counting starts from the day this was added.
              </p>
            ) : (
              <ol className="divide-y divide-gray-200">
                {data.sources.map((row) => {
                  const share = data.total > 0 ? Math.round((row.visits / data.total) * 100) : 0;
                  // "Direct" and the folded tail are not one source, so there is nothing to open.
                  const canOpen = row.source !== 'direct' && row.source !== 'everything_else';
                  const isOpen = canOpen && open === row.source;
                  const summary = (
                    <>
                      <div className="flex items-baseline justify-between gap-3 text-sm">
                        <span className="flex min-w-0 items-center gap-1.5 font-medium text-[#020E1C]">
                          <span className="truncate">{SOURCE_LABELS[row.source] ?? row.source}</span>
                          {canOpen && (
                            <ChevronDown
                              className={`h-4 w-4 shrink-0 text-gray-400 transition-transform ${isOpen ? 'rotate-180' : ''}`}
                              aria-hidden
                            />
                          )}
                        </span>
                        <span className="shrink-0 tabular-nums text-[#020E1C]">
                          <span className="font-semibold">{row.visits.toLocaleString()}</span>
                          <span className="ml-2 text-gray-500">{share}%</span>
                        </span>
                      </div>
                      <div className="mt-1 h-2 rounded bg-gray-200" aria-hidden>
                        <div
                          className="h-2 rounded bg-[#6E0114]"
                          style={{ width: `${largest > 0 ? Math.max((row.visits / largest) * 100, 1) : 0}%` }}
                        />
                      </div>
                      {canOpen && (
                        <p className="mt-1.5 text-xs text-gray-600">
                          {plural(row.accounts, 'account')} created · {plural(row.orders, 'order')}
                          {row.orders > 0 && ` · ${formatPrice(row.revenue)}`}
                        </p>
                      )}
                    </>
                  );
                  return (
                    <li key={row.source} className="py-3 first:pt-0">
                      {canOpen ? (
                        <button
                          type="button"
                          onClick={() => setOpen(isOpen ? null : row.source)}
                          aria-expanded={isOpen}
                          className="-mx-2 block w-[calc(100%+1rem)] rounded px-2 py-1 text-left hover:bg-black/[0.03]"
                        >
                          {summary}
                        </button>
                      ) : (
                        <div className="py-1">{summary}</div>
                      )}
                      {isOpen && <SourceDetailPanel source={row.source} days={days} />}
                    </li>
                  );
                })}
              </ol>
            )}
            <p className="mt-4 text-xs text-gray-500">
              Tap a source to see its visits, the accounts created from it and what those people bought.
              &ldquo;Direct or unknown&rdquo; is people who typed the address or used a bookmark, plus clicks from
              apps that hide where they came from.
            </p>
          </div>

          <div className="rounded-lg border border-gray-200 bg-[#FFFFF3] p-4 sm:p-6">
            <h3 className="text-lg font-semibold text-[#020E1C]">Links for your bios</h3>
            <p className="mt-1 text-sm text-gray-600">
              Apps like TikTok often hide where a click came from. Put the matching link in each bio and every
              click is counted under that platform for certain. The ending works on any page of the site, and any
              other word (?from=flyer) shows up as its own row.
            </p>
            <ul className="mt-3 divide-y divide-gray-200">
              {BIO_LINKS.map((link) => (
                <BioLink key={link.source} label={link.label} url={`${siteUrl}/?from=${link.source}`} />
              ))}
            </ul>
          </div>
        </div>
      )}
    </Section>
  );
}

export function AnalyticsTab() {
  return (
    <div className="space-y-10">
      <ListingViewsSection />
      <TrafficSourcesSection />
      {/* New analytics sections go here, one component each. */}
    </div>
  );
}
