import { notFound } from 'next/navigation';
import { PriceGuide } from '@/components/brand/PriceGuide';
import { listingsForModel, modelFromSlug, modelPath } from '@/lib/models';
import { formatPrice } from '@/lib/format';
import { bySeries, priceGuidePath } from '@/lib/price-guide';
import { loadGuides } from '@/lib/price-guide-data';
import { SITE_NAME, brandFromSlug, brandPath } from '@/lib/seo';

/**
 * "/guitars/gibson/les-paul/prices": what that model has actually sold for here. The
 * model's own page is for buying one; this is for the person asking what one is worth.
 * A model only has this page once enough of them have sold (lib/price-guide.ts).
 */

interface PageProps {
  params: Promise<{ brand: string; model: string }>;
}

// No page is built up front; each is built the first time it is asked for and then
// served from the cache. Without this Next renders it again for every visit.
export function generateStaticParams() {
  return [];
}

async function loadGuide(brandSlug: string, modelSlug: string) {
  const brand = brandFromSlug(brandSlug);
  if (!brand) return null;
  const model = modelFromSlug(brand, modelSlug);
  if (!model) return null;

  const { active, sold, guides } = await loadGuides();
  const guide = guides.find((entry) => entry.brand === brand && entry.model === model);
  if (!guide) return null;

  return {
    brand,
    model,
    guide,
    guides,
    inStock: listingsForModel(active, brand, model),
    sold: listingsForModel(sold, brand, model),
  };
}

export async function generateMetadata({ params }: PageProps) {
  const { brand: brandSlug, model: modelSlug } = await params;
  const data = await loadGuide(brandSlug, modelSlug);
  if (!data) return { title: 'Price guide not found' };

  const { guide } = data;
  const title = `Used ${guide.name} Prices: What They Actually Sell For`;
  const description = `A used ${guide.name} typically sells for ${formatPrice(guide.median)} here, from ${formatPrice(guide.low)} to ${formatPrice(guide.high)} across ${guide.sold} real sales at ${SITE_NAME}. Every sale is listed with its price.`;

  return {
    title,
    description,
    alternates: { canonical: guide.href },
    openGraph: { title: `${title} | ${SITE_NAME}`, description, url: guide.href },
  };
}

export default async function ModelPricesPage({ params }: PageProps) {
  const { brand: brandSlug, model: modelSlug } = await params;
  const data = await loadGuide(brandSlug, modelSlug);
  if (!data) notFound();

  const { brand, model, guide, guides, inStock, sold } = data;

  return (
    <PriceGuide
      name={guide.name}
      path={guide.href}
      trail={[
        { label: 'Shop by brand', href: '/guitars' },
        { label: brand, href: brandPath(brand) },
        { label: model, href: modelPath(brand, model) },
      ]}
      shopHref={modelPath(brand, model)}
      inStock={inStock}
      sold={sold}
      breakdown={{
        title: `${guide.name} prices by series`,
        lead: `Not every ${model} is the same guitar. These are the series named in the listings, each with what it typically went for.`,
        columnLabel: 'Series',
        rows: bySeries(sold),
      }}
      related={[
        { label: `All ${brand}`, href: priceGuidePath(brand), note: 'Every model' },
        ...guides
          .filter((entry) => entry.brand === brand && entry.model && entry.model !== model)
          .map((entry) => ({
            label: entry.model as string,
            href: entry.href,
            note: `Typical ${formatPrice(entry.median)}`,
          })),
        { label: 'All guides', href: '/price-guide', note: 'Every maker' },
      ]}
    />
  );
}
