import { notFound } from 'next/navigation';
import { PriceGuide } from '@/components/brand/PriceGuide';
import { listingsForBrand } from '@/lib/catalog';
import { formatPrice } from '@/lib/format';
import { guideRow, type GuideRow } from '@/lib/price-guide';
import { loadGuides } from '@/lib/price-guide-data';
import { listingsForModel } from '@/lib/models';
import { SITE_NAME, brandFromSlug, brandPath } from '@/lib/seo';

/**
 * "/guitars/gibson/prices": what a maker's guitars have sold for here, split by model,
 * with each model linking on to its own guide where it has one.
 */

interface PageProps {
  params: Promise<{ brand: string }>;
}

// No page is built up front; each is built the first time it is asked for and then
// served from the cache. Without this Next renders it again for every visit.
export function generateStaticParams() {
  return [];
}

async function loadGuide(slug: string) {
  const brand = brandFromSlug(slug);
  if (!brand) return null;

  const { active, sold, guides } = await loadGuides();
  const guide = guides.find((entry) => entry.brand === brand && entry.model === null);
  if (!guide) return null;

  return {
    brand,
    guide,
    guides,
    inStock: listingsForBrand(active, brand),
    sold: listingsForBrand(sold, brand),
  };
}

export async function generateMetadata({ params }: PageProps) {
  const { brand: slug } = await params;
  const data = await loadGuide(slug);
  if (!data) return { title: 'Price guide not found' };

  const { guide } = data;
  const title = `Used ${guide.name} Guitar Prices: What They Actually Sell For`;
  const description = `A used ${guide.name} guitar typically sells for ${formatPrice(guide.median)} here, from ${formatPrice(guide.low)} to ${formatPrice(guide.high)} across ${guide.sold} real sales at ${SITE_NAME}. Broken down by model, with every sale listed.`;

  return {
    title,
    description,
    alternates: { canonical: guide.href },
    openGraph: { title: `${title} | ${SITE_NAME}`, description, url: guide.href },
  };
}

export default async function BrandPricesPage({ params }: PageProps) {
  const { brand: slug } = await params;
  const data = await loadGuide(slug);
  if (!data) notFound();

  const { brand, guide, guides, inStock, sold } = data;
  const modelRows = guides
    .filter((entry) => entry.brand === brand && entry.model)
    .map((entry) =>
      guideRow(entry.model as string, listingsForModel(sold, brand, entry.model as string), entry.href),
    )
    .filter((row): row is GuideRow => row !== null);

  return (
    <PriceGuide
      name={brand}
      path={guide.href}
      trail={[
        { label: 'Shop by brand', href: '/guitars' },
        { label: brand, href: brandPath(brand) },
      ]}
      shopHref={brandPath(brand)}
      inStock={inStock}
      sold={sold}
      breakdown={{
        title: `${brand} prices by model`,
        lead: `The ${brand} models sold here often enough to have a guide of their own. Follow one for its full record.`,
        columnLabel: 'Model',
        rows: modelRows,
      }}
      related={[
        ...guides
          .filter((entry) => entry.model === null && entry.brand !== brand)
          .map((entry) => ({
            label: entry.brand,
            href: entry.href,
            note: `Typical ${formatPrice(entry.median)}`,
          })),
        { label: 'All guides', href: '/price-guide', note: 'Every maker' },
      ]}
    />
  );
}
