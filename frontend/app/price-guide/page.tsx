import Link from 'next/link';
import { priceStats } from '@/lib/catalog';
import { formatPrice } from '@/lib/format';
import { loadGuides } from '@/lib/price-guide-data';
import { yearSpan } from '@/lib/price-guide';

export const metadata = {
  title: 'Used Guitar Price Guide: Real Sale Prices',
  description:
    "What used Gibson, Fender, PRS and other guitars actually sell for, worked out from every guitar Luke's Guitar Shop has sold. Typical price and range by maker and model.",
  alternates: { canonical: '/price-guide' },
  openGraph: { url: '/price-guide' },
};

/**
 * The index of the price guides: every maker with enough sales on record, and its
 * models underneath, each with a typical price and a link to the full guide.
 */
export default async function PriceGuideIndexPage() {
  const { sold, guides } = await loadGuides();
  const stats = priceStats(sold);
  const span = yearSpan(sold);
  const makers = guides.filter((entry) => entry.model === null);

  if (!stats || makers.length === 0) {
    return (
      <div className="mx-auto max-w-[1320px] pt-4 pb-16">
        <h1 className="font-heading text-3xl text-primary sm:text-5xl">Used guitar price guide</h1>
        <p className="mt-6 text-foreground/75">
          The price guide is unavailable right now.{' '}
          <Link href="/sold" className="underline hover:text-primary">
            See the sold archive
          </Link>
          .
        </p>
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-[1320px] pb-[clamp(40px,6vw,80px)] md:pt-4">
      <p className="label-mono flex items-center gap-3 text-primary">
        <span className="inline-block h-px w-[34px] bg-primary" />
        Price guide
      </p>
      <h1 className="mt-3 font-heading text-[clamp(38px,7vw,84px)] leading-[0.94] text-balance">
        What used guitars actually sell for
      </h1>
      <p className="mt-5 max-w-[62ch] text-[clamp(16px,1.5vw,19px)] leading-[1.55] text-foreground/75">
        Typical prices worked out from the {sold.length} guitars this shop has sold
        {span ? ` since ${span.first}` : ''}: real sales, not asking prices. Across all of them
        the typical guitar went for {formatPrice(stats.median)}. Pick a maker or a model for its
        full record, with every sale listed.
      </p>

      {makers.map((maker) => {
        const models = guides.filter((entry) => entry.brand === maker.brand && entry.model);
        return (
          <section
            key={maker.brand}
            aria-labelledby={`maker-${maker.href}`}
            className="mt-[clamp(36px,5vw,60px)]"
          >
            <div className="flex items-end justify-between gap-4 border-b border-foreground pb-3">
              <h2 id={`maker-${maker.href}`} className="font-heading text-[clamp(26px,3.6vw,40px)] leading-none">
                <Link href={maker.href} className="transition-colors hover:text-primary">
                  Used {maker.brand} prices
                </Link>
              </h2>
              <p className="label-mono shrink-0 text-foreground/60">{maker.sold} sold</p>
            </div>
            <table className="w-full border-collapse text-left">
              <caption className="sr-only">Used {maker.brand} sale prices by model</caption>
              <thead>
                <tr className="border-b border-foreground/15">
                  <th scope="col" className="label-mono-sm py-2.5 pr-3 font-normal text-foreground/60">Guide</th>
                  <th scope="col" className="label-mono-sm py-2.5 pr-3 text-right font-normal text-foreground/60">Sold</th>
                  <th scope="col" className="label-mono-sm py-2.5 pr-3 text-right font-normal text-foreground/60">Typical</th>
                  <th scope="col" className="label-mono-sm hidden py-2.5 text-right font-normal text-foreground/60 sm:table-cell">Range</th>
                </tr>
              </thead>
              <tbody>
                {[maker, ...models].map((entry) => (
                  <tr key={entry.href} className="border-b border-foreground/15">
                    <th scope="row" className="py-3 pr-3 text-[15px] font-semibold sm:text-base">
                      <Link
                        href={entry.href}
                        className="underline decoration-foreground/30 underline-offset-4 hover:text-primary hover:decoration-primary"
                      >
                        {entry.model ? `${entry.brand} ${entry.model}` : `All ${entry.brand} guitars`}
                      </Link>
                    </th>
                    <td className="py-3 pr-3 text-right font-mono text-sm text-foreground/70">{entry.sold}</td>
                    <td className="py-3 pr-3 text-right font-heading text-xl leading-none">
                      {formatPrice(entry.median)}
                    </td>
                    <td className="hidden py-3 text-right font-mono text-sm whitespace-nowrap text-foreground/70 sm:table-cell">
                      {formatPrice(entry.low)}–{formatPrice(entry.high)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
        );
      })}

      <p className="mt-[clamp(36px,5vw,60px)] max-w-[62ch] text-[17px] leading-[1.6] text-foreground/75">
        &ldquo;Typical&rdquo; is the median: half of the guitars sold at or below it. A maker or
        model is listed once five or more have sold here. Looking for one sale in particular? The{' '}
        <Link href="/sold" className="underline hover:text-primary">
          sold archive
        </Link>{' '}
        has every guitar, and if you have one to sell you can{' '}
        <Link href="/trade-in" className="underline hover:text-primary">
          get an offer
        </Link>
        .
      </p>
    </div>
  );
}
