import { MetadataRoute } from 'next';
import { brandPath, listingPath } from '@/lib/seo';
import { isIndexableModel, modelPath, summarizeModels } from '@/lib/models';
import { fetchMerchProducts } from '@/lib/merch';
import { listGuides } from '@/lib/price-guide-data';
import { soldPageCount, soldPagePath } from '@/lib/sold-archive';
import {
  getSoldCount,
  getSoldListings,
  isIndexableBrand,
  summarizeBrands,
  type CatalogListing,
} from '@/lib/catalog';

interface Listing {
  id: string;
  listing_title: string;
  scraped_at: string;
  disabled?: boolean;
  original_price?: number | null;
}

async function getListings(): Promise<Listing[]> {
  // Use production API URL directly for server-side fetch
  const apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL ||
    process.env.API_BASE_URL ||
    'https://guitar-price-api.fly.dev/api';

  try {
    const res = await fetch(`${apiBaseUrl}/listings`, {
      next: { revalidate: 300 },
    });

    if (!res.ok) {
      console.error('Sitemap: Failed to fetch listings:', res.status);
      return [];
    }

    return await res.json();
  } catch (error) {
    console.error('Sitemap: Error fetching listings:', error);
    return [];
  }
}

export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const siteUrl = process.env.NEXT_PUBLIC_SITE_URL || 'https://lukesguitarshop.com';
  const listings = await getListings();

  // Static pages
  const staticPages: MetadataRoute.Sitemap = [
    {
      url: siteUrl,
      lastModified: new Date(),
      changeFrequency: 'daily',
      priority: 1,
    },
    {
      url: `${siteUrl}/shop-info`,
      lastModified: new Date(),
      changeFrequency: 'weekly',
      priority: 0.7,
    },
    {
      url: `${siteUrl}/sold`,
      lastModified: new Date(),
      changeFrequency: 'weekly',
      priority: 0.6,
    },
    {
      url: `${siteUrl}/return-policy`,
      changeFrequency: 'monthly',
      priority: 0.5,
    },
    {
      url: `${siteUrl}/trade-in`,
      changeFrequency: 'monthly',
      priority: 0.6,
    },
    {
      url: `${siteUrl}/contact`,
      changeFrequency: 'monthly',
      priority: 0.4,
    },
  ];

  // Dynamic listing pages (only active listings)
  const listingPages: MetadataRoute.Sitemap = listings
    .filter((listing) => !listing.disabled)
    .map((listing) => ({
      url: `${siteUrl}${listingPath(listing.id, listing.listing_title)}`,
      lastModified: new Date(listing.scraped_at),
      changeFrequency: 'weekly' as const,
      priority: 0.8,
    }));

  // Brand pages, limited to the ones with enough on them to be worth indexing.
  const active = listings.filter((listing) => !listing.disabled) as unknown as CatalogListing[];
  const sold = await getSoldListings();
  const brands = summarizeBrands(active, sold).filter(isIndexableBrand);
  const models = summarizeModels(active, sold).filter(isIndexableModel);
  const brandPages: MetadataRoute.Sitemap =
    brands.length === 0
      ? []
      : [
          { url: `${siteUrl}/guitars`, changeFrequency: 'weekly', priority: 0.7 },
          ...brands.map((summary) => ({
            url: `${siteUrl}${brandPath(summary.brand)}`,
            changeFrequency: 'weekly' as const,
            priority: summary.inStock > 0 ? 0.8 : 0.5,
          })),
          ...models.map((summary) => ({
            url: `${siteUrl}${modelPath(summary.brand, summary.model)}`,
            changeFrequency: 'weekly' as const,
            priority: summary.inStock > 0 ? 0.8 : 0.5,
          })),
        ];

  // Sold guitars keep their pages (photos, write-up, the price it went for) and those
  // pages are indexable, but the sold page only links the newest few. Without these
  // entries Google has no way to find the rest.
  const soldPages: MetadataRoute.Sitemap = sold.map((listing) => ({
    url: `${siteUrl}${listingPath(listing.id, listing.listing_title)}`,
    changeFrequency: 'yearly' as const,
    priority: 0.3,
  }));

  // Price guides exist only where enough has sold; the index is listed with them.
  const guides = listGuides(active, sold);
  const guidePages: MetadataRoute.Sitemap =
    guides.length === 0
      ? []
      : [
          { url: `${siteUrl}/price-guide`, changeFrequency: 'weekly', priority: 0.7 },
          ...guides.map((guide) => ({
            url: `${siteUrl}${guide.href}`,
            changeFrequency: 'weekly' as const,
            priority: 0.6,
          })),
        ];

  // Pages two onward of the sold archive (page one is /sold, above).
  const allSold = await getSoldCount();
  const soldArchivePages: MetadataRoute.Sitemap = Array.from(
    { length: soldPageCount(allSold) - 1 },
    (_, index) => ({
      url: `${siteUrl}${soldPagePath(index + 2)}`,
      changeFrequency: 'weekly' as const,
      priority: 0.3,
    }),
  );

  const merch = await fetchMerchProducts();
  const merchPages: MetadataRoute.Sitemap =
    merch.length === 0
      ? []
      : [
          { url: `${siteUrl}/merch`, changeFrequency: 'weekly', priority: 0.5 },
          ...merch.map((product) => ({
            url: `${siteUrl}/merch/${product.id}`,
            changeFrequency: 'weekly' as const,
            priority: 0.5,
          })),
        ];

  return [
    ...staticPages,
    ...brandPages,
    ...guidePages,
    ...listingPages,
    ...merchPages,
    ...soldArchivePages,
    ...soldPages,
  ];
}
