import { Fragment } from 'react';
import Link from 'next/link';
import { ListingCard } from '@/components/listing/ListingCard';
import { toCardData } from '@/components/brand/Showcase';
import { priceStats, type CatalogListing } from '@/lib/catalog';
import { formatPrice } from '@/lib/format';
import { jsonLdHtml } from '@/lib/json-ld';
import {
  byCondition,
  byYear,
  middleHalf,
  newestSalesFirst,
  saleDate,
  yearSpan,
  type GuideRow,
} from '@/lib/price-guide';
import { getSiteUrl, listingPath } from '@/lib/seo';

/**
 * A price guide for one maker or one model: what its guitars have actually gone for in
 * this shop, broken down a few ways, with every sale listed underneath. All of it is
 * computed from the sold archive handed in.
 */

export interface PriceGuideProps {
  /** How the subject reads in a sentence: "Gibson", "Gibson Les Paul". */
  name: string;
  /** This page's own path. */
  path: string;
  /** Breadcrumb steps between Home and this page. */
  trail: { label: string; href: string }[];
  /** Where the guitars themselves are: the maker's or the model's page. */
  shopHref: string;
  inStock: CatalogListing[];
  sold: CatalogListing[];
  /** The table that splits the sales up: by series for a model, by model for a maker. */
  breakdown: { title: string; lead: string; columnLabel: string; rows: GuideRow[] };
  related: { label: string; href: string; note: string }[];
}

function range(row: { low: number; high: number }): string {
  return row.low === row.high
    ? formatPrice(row.low)
    : `${formatPrice(row.low)}–${formatPrice(row.high)}`;
}

function saleMonth(listing: CatalogListing): string {
  const date = saleDate(listing);
  return Number.isNaN(date.getTime())
    ? ''
    : date.toLocaleDateString('en-US', { month: 'short', year: 'numeric', timeZone: 'UTC' });
}

function SectionHeading({ kicker, children, id }: { kicker: string; children: React.ReactNode; id: string }) {
  return (
    <>
      <p className="label-mono flex items-center gap-3 text-primary">
        <span className="inline-block h-px w-[34px] bg-primary" />
        {kicker}
      </p>
      <h2 id={id} className="mt-3 font-heading text-[clamp(28px,4.2vw,48px)] leading-[1.02] text-balance">
        {children}
      </h2>
    </>
  );
}

function GuideTable({ columnLabel, rows, caption }: { columnLabel: string; rows: GuideRow[]; caption: string }) {
  return (
    <table className="mt-6 w-full border-collapse text-left">
      <caption className="sr-only">{caption}</caption>
      <thead>
        <tr className="border-b border-foreground">
          <th scope="col" className="label-mono-sm py-2.5 pr-3 font-normal text-foreground/60">{columnLabel}</th>
          <th scope="col" className="label-mono-sm py-2.5 pr-3 text-right font-normal text-foreground/60">Sold</th>
          <th scope="col" className="label-mono-sm py-2.5 pr-3 text-right font-normal text-foreground/60">Typical</th>
          <th scope="col" className="label-mono-sm hidden py-2.5 text-right font-normal text-foreground/60 sm:table-cell">Range</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.label} className="border-b border-foreground/15">
            <th scope="row" className="py-3 pr-3 text-[15px] font-semibold sm:text-base">
              {row.href ? (
                <Link href={row.href} className="underline decoration-foreground/30 underline-offset-4 hover:text-primary hover:decoration-primary">
                  {row.label}
                </Link>
              ) : (
                row.label
              )}
            </th>
            <td className="py-3 pr-3 text-right font-mono text-sm text-foreground/70">{row.count}</td>
            <td className="py-3 pr-3 text-right font-heading text-xl leading-none">{formatPrice(row.median)}</td>
            <td className="hidden py-3 text-right font-mono text-sm whitespace-nowrap text-foreground/70 sm:table-cell">
              {range(row)}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function PriceGuide({ name, path, trail, shopHref, inStock, sold, breakdown, related }: PriceGuideProps) {
  const siteUrl = getSiteUrl();
  const stats = priceStats(sold);
  if (!stats) return null;

  const middle = middleHalf(sold);
  const span = yearSpan(sold);
  const conditions = byCondition(sold);
  const years = byYear(sold);
  const sales = newestSalesFirst(sold);
  const fromPrice = inStock.length > 0 ? Math.min(...inStock.map((l) => l.price)) : null;
  const spanText = span
    ? span.first === span.last
      ? `in ${span.first}`
      : `between ${span.first} and ${span.last}`
    : '';

  const record: { label: string; value: string }[] = [
    { label: 'Sales on record', value: String(sold.length) },
    { label: 'Typical price', value: formatPrice(stats.median) },
    ...(middle ? [{ label: 'Middle half', value: range(middle) }] : []),
    { label: 'Lowest', value: formatPrice(stats.low) },
    { label: 'Highest', value: formatPrice(stats.high) },
  ];

  const jsonLd = {
    '@context': 'https://schema.org',
    '@type': 'BreadcrumbList',
    itemListElement: [
      { '@type': 'ListItem', position: 1, name: 'Home', item: siteUrl },
      ...trail.map((crumb, index) => ({
        '@type': 'ListItem',
        position: index + 2,
        name: crumb.label,
        item: `${siteUrl}${crumb.href}`,
      })),
      {
        '@type': 'ListItem',
        position: trail.length + 2,
        name: `Used ${name} prices`,
        item: `${siteUrl}${path}`,
      },
    ],
  };

  return (
    <>
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: jsonLdHtml(jsonLd) }} />

      {/* ───────── Hero: the answer, and the figures behind it ───────── */}
      <section className="bg-foreground text-background">
        <div className="mx-auto grid max-w-[1320px] gap-10 px-5 pt-8 pb-12 md:grid-cols-[minmax(0,1.25fr)_minmax(0,0.75fr)] md:items-end md:gap-[clamp(32px,5vw,72px)] md:pt-12 md:pb-[clamp(48px,6vw,80px)]">
          <div className="min-w-0">
            <nav aria-label="Breadcrumb" className="label-mono-sm text-background/55">
              <Link href="/" className="transition-colors hover:text-background">
                Home
              </Link>
              <span className="mx-2">/</span>
              {trail.map((crumb) => (
                <Fragment key={crumb.href}>
                  <Link href={crumb.href} className="transition-colors hover:text-background">
                    {crumb.label}
                  </Link>
                  <span className="mx-2">/</span>
                </Fragment>
              ))}
              <span className="text-background">Prices</span>
            </nav>

            <h1 className="mt-[clamp(22px,4vw,44px)]">
              <span className="label-mono flex items-center gap-3 text-muted-foreground">
                <span className="inline-block h-px w-[34px] bg-muted-foreground" />
                Price guide
              </span>
              <span className="mt-3 block font-heading text-[clamp(36px,6.4vw,84px)] leading-[0.94] text-balance">
                What a used {name} sells for
              </span>
            </h1>

            <p className="mt-6 max-w-[56ch] text-[clamp(16px,1.5vw,19px)] leading-[1.55] text-background/80">
              A used {name} typically sells for about {formatPrice(stats.median)} at this shop. That
              is the middle price of the {sold.length} sold here {spanText}
              {middle
                ? `, and half of them went for between ${formatPrice(middle.low)} and ${formatPrice(middle.high)}`
                : ''}
              . Every one of those sales is listed below with its price.
            </p>
          </div>

          <div className="receipt w-full max-w-[340px] text-foreground md:justify-self-end">
            <div className="receipt-rule" />
            <div className="px-4 pt-3.5 pb-4">
              <p className="label-mono-sm mb-3 text-foreground/60">Used {name}, sold here</p>
              <dl className="grid gap-2.5">
                {record.map((row, index) => (
                  <div
                    key={row.label}
                    className={
                      index === record.length - 1
                        ? 'flex items-baseline justify-between gap-4'
                        : 'flex items-baseline justify-between gap-4 border-b border-dashed border-foreground/28 pb-2.5'
                    }
                  >
                    <dt className="label-mono-sm text-foreground/60">{row.label}</dt>
                    <dd className="m-0 font-heading text-[22px] leading-none whitespace-nowrap">{row.value}</dd>
                  </div>
                ))}
              </dl>
            </div>
          </div>
        </div>
      </section>

      <div className="mx-auto max-w-[1320px] px-5">
        {/* ───────── The breakdowns ───────── */}
        <div className="grid gap-x-[clamp(32px,5vw,72px)] gap-y-[clamp(44px,6vw,72px)] pt-[clamp(40px,6vw,76px)] lg:grid-cols-2">
          {breakdown.rows.length > 0 && (
            <section aria-labelledby="breakdown" className="min-w-0">
              <SectionHeading kicker="From the sold ledger" id="breakdown">
                {breakdown.title}
              </SectionHeading>
              <p className="mt-4 max-w-[52ch] text-[17px] leading-[1.6] text-foreground/75">{breakdown.lead}</p>
              <GuideTable columnLabel={breakdown.columnLabel} rows={breakdown.rows} caption={breakdown.title} />
            </section>
          )}

          {conditions.length > 1 && (
            <section aria-labelledby="condition" className="min-w-0">
              <SectionHeading kicker="Condition" id="condition">
                How much does condition change the price?
              </SectionHeading>
              <p className="mt-4 max-w-[52ch] text-[17px] leading-[1.6] text-foreground/75">
                The typical price of a used {name} sold here, by the condition it was graded at.
                Different models sit in each grade, so read this as a guide rather than a rule.
              </p>
              <GuideTable
                columnLabel="Condition"
                rows={conditions}
                caption={`Used ${name} sale prices by condition`}
              />
            </section>
          )}

          {years.length > 1 && (
            <section aria-labelledby="years" className="min-w-0">
              <SectionHeading kicker="Over time" id="years">
                Used {name} prices by year
              </SectionHeading>
              <p className="mt-4 max-w-[52ch] text-[17px] leading-[1.6] text-foreground/75">
                Sales grouped by the year each guitar was listed. The mix of models changes from
                year to year, so a jump here can be a different kind of {name} as much as a
                change in the market.
              </p>
              <GuideTable columnLabel="Year" rows={years} caption={`Used ${name} sale prices by year`} />
            </section>
          )}

          <section aria-labelledby="method" className="min-w-0">
            <SectionHeading kicker="How to read this" id="method">
              Where these numbers come from
            </SectionHeading>
            <div className="mt-4 max-w-[52ch] space-y-4 text-[17px] leading-[1.6] text-foreground/75">
              <p>
                Every figure on this page is worked out from guitars this shop sold itself: the
                price on the listing when it went, not an asking price from somewhere else and
                not an estimate.
              </p>
              <p>
                &ldquo;Typical&rdquo; is the median, the price half of the guitars sold at or
                below. One very expensive or very cheap guitar does not drag it around the way
                it would an average. A row only appears once at least three guitars are behind
                it.
              </p>
              <p>
                It is one small shop&apos;s record, so use it alongside other sources. If you
                are pricing a {name} to sell,{' '}
                <Link href="/trade-in" className="underline hover:text-primary">
                  send photos for an offer
                </Link>
                .
              </p>
            </div>
          </section>
        </div>

        {/* ───────── In stock now ───────── */}
        <section aria-labelledby="in-stock" className="mt-[clamp(48px,7vw,92px)]">
          <div className="flex flex-col items-start gap-4 border-b border-foreground/15 pb-4 sm:flex-row sm:items-end sm:justify-between">
            <div>
              <SectionHeading kicker="For sale now" id="in-stock">
                {name} <span className="text-primary">in stock</span>
              </SectionHeading>
            </div>
            <Link
              href={shopHref}
              className="label-mono shrink-0 border-b border-foreground/30 pb-1 text-foreground/70 transition-colors hover:border-primary hover:text-primary"
            >
              {name} guitars →
            </Link>
          </div>
          {inStock.length > 0 ? (
            <>
              <p className="mt-5 max-w-[62ch] text-[17px] leading-[1.6] text-foreground/75">
                {inStock.length === 1 ? 'One is' : `${inStock.length} are`} for sale right now
                {fromPrice !== null ? `, from ${formatPrice(fromPrice)}` : ''}. Each has 14 or more
                photos of the exact guitar and ships free and insured.
              </p>
              <div className="mt-7 grid grid-cols-1 gap-8 md:grid-cols-[repeat(auto-fill,minmax(268px,1fr))] md:gap-[clamp(20px,2.4vw,32px)]">
                {inStock.map((listing) => (
                  <ListingCard key={listing.id} listing={toCardData(listing)} />
                ))}
              </div>
            </>
          ) : (
            <p className="mt-5 max-w-[62ch] text-[17px] leading-[1.6] text-foreground/75">
              None in stock today.{' '}
              <Link href="/contact" className="underline hover:text-primary">
                Tell me what you&apos;re after
              </Link>{' '}
              and I&apos;ll let you know when one lands, or{' '}
              <Link href="/#inventory" className="underline hover:text-primary">
                see everything in stock
              </Link>
              .
            </p>
          )}
        </section>

        {/* ───────── Every sale ───────── */}
        <section aria-labelledby="sales" className="mt-[clamp(48px,7vw,92px)]">
          <div className="flex items-end justify-between gap-4 border-b border-foreground pb-4">
            <div>
              <SectionHeading kicker="The full record" id="sales">
                Every {name} sold here
              </SectionHeading>
            </div>
            <p className="label-mono shrink-0 pb-1 text-foreground/60">{sold.length} sales</p>
          </div>
          <ol>
            {sales.map((listing) => (
              <li key={listing.id} className="border-b border-foreground/15">
                <Link
                  href={listingPath(listing.id, listing.listing_title)}
                  className="group grid grid-cols-[1fr_auto] items-baseline gap-x-4 gap-y-1 py-3.5"
                >
                  <span className="text-[15px] leading-snug font-semibold text-pretty transition-colors group-hover:text-primary sm:text-base">
                    {listing.listing_title}
                  </span>
                  <span className="font-heading text-xl leading-none">
                    {formatPrice(listing.price, listing.currency)}
                  </span>
                  <span className="label-mono-sm col-span-2 text-foreground/55">
                    {[listing.condition, saleMonth(listing)].filter(Boolean).join(' · ')}
                  </span>
                </Link>
              </li>
            ))}
          </ol>
        </section>

        {/* ───────── Other guides ───────── */}
        {related.length > 0 && (
          <section aria-label="More price guides" className="mt-[clamp(48px,7vw,92px)]">
            <h2 className="label-mono flex items-center gap-3 text-primary">
              <span className="inline-block h-px w-[34px] bg-primary" />
              More price guides
            </h2>
            <ul className="mt-5 grid grid-cols-2 border-t border-l border-foreground/15 sm:grid-cols-3 lg:grid-cols-6">
              {related.map((link) => (
                <li key={link.href} className="border-r border-b border-foreground/15">
                  <Link
                    href={link.href}
                    className="group flex h-full min-h-[88px] flex-col justify-between gap-3 p-4 transition-colors hover:bg-foreground hover:text-background"
                  >
                    <span className="font-heading text-[22px] leading-none">{link.label}</span>
                    <span className="label-mono-sm text-foreground/55 transition-colors group-hover:text-background/70">
                      {link.note}
                    </span>
                  </Link>
                </li>
              ))}
            </ul>
          </section>
        )}
      </div>

      <div className="h-[clamp(56px,8vw,104px)]" />
    </>
  );
}
