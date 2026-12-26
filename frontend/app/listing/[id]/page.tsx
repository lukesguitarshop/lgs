import { cache } from 'react';
import Link from 'next/link';
import { notFound, permanentRedirect } from 'next/navigation';
import ListingDetail from './ListingDetail';
import { ProductJsonLd } from './ProductJsonLd';
import { BreadcrumbJsonLd } from './BreadcrumbJsonLd';
import { BuyerReviews } from './BuyerReviews';
import { ListingCard } from '@/components/listing/ListingCard';
import { getAllReviews, reviewsForListing } from '@/lib/reviews';
import { getActiveListings, similarListings } from '@/lib/catalog';
import { LIVE_TTL, SOLD_LISTING_TTL, listingTag, readApi } from '@/lib/server-fetch';
import { extractModel, modelPath } from '@/lib/models';
import {
  brandPath,
  extractBrand,
  feedCondition,
  formatPrice,
  getSiteUrl,
  isPurchasable,
  listingIdFromParam,
  listingMetaDescription,
  listingPath,
} from '@/lib/seo';

interface Listing {
  id: string;
  listing_title: string;
  description: string | null;
  condition: string | null;
  images: string[];
  reverb_link: string | null;
  price: number;
  original_price: number | null;
  currency: string;
  scraped_at: string;
  listed_at: string | null;
  disabled?: boolean;
  /**
   * Reservation state. This fetch is unauthenticated, so the server always returns
   * the anonymous shape here — `reserved_for_me` is resolved client-side by
   * ListingDetail, which is also what keeps the holder's identity out of SSR/cache.
   */
  is_reserved?: boolean;
  reservation_badge?: string | null;
  reservation_message?: string | null;
  reserved_for_me?: boolean;
  accepts_offers?: boolean;
}

/**
 * One guitar, or null when there is none. The page is cached: a guitar for sale for five
 * minutes, a sold one for a day. The first read finds out which it is; asking again with
 * the short lifetime is what gives a guitar still for sale the shorter one. ListingDetail
 * checks price and availability again in the browser, so a visitor never acts on an old copy.
 */
const getListing = cache(async (id: string): Promise<Listing | null> => {
  if (!/^[0-9a-f]{24}$/i.test(id)) return null;
  const read = (revalidate: number) =>
    readApi<Listing>(`/listings/${id}`, { revalidate, tags: [listingTag(id)] });

  const listing = await read(SOLD_LISTING_TTL);
  return listing?.disabled ? listing : read(LIVE_TTL);
});

// Pages are built the first time each is asked for, then cached.
export function generateStaticParams() {
  return [];
}

interface PageProps {
  params: Promise<{ id: string }>;
}

export default async function ListingPage({ params }: PageProps) {
  // The segment is "<title-words>-<id>" now, and still the bare id on every link made
  // before that (emails, old Google results, the cart). Either way the id is the key.
  const { id: segment } = await params;
  const listing = await getListing(listingIdFromParam(segment));

  if (!listing) {
    notFound();
  }

  // One address per guitar: anything else (bare id, an old or mistyped title) is sent
  // permanently to the current one, so Google never sees the same page twice.
  const canonicalPath = listingPath(listing.id, listing.listing_title);
  if (`/listing/${segment}` !== canonicalPath) {
    permanentRedirect(canonicalPath);
  }

  const brand = extractBrand(listing.listing_title);
  const model = extractModel(listing.listing_title);
  // A sold guitar's page stays up for the people still arriving from Google and old
  // links, and points them at what they can actually buy.
  const similar = listing.disabled ? similarListings(listing, await getActiveListings(SOLD_LISTING_TTL), 4) : [];
  // Only a guitar that has sold can have a review from its buyer.
  const reviews = listing.disabled
    ? reviewsForListing(await getAllReviews(), listing.listing_title)
    : [];

  return (
    <>
      <ProductJsonLd listing={listing} reviews={reviews} />
      <BreadcrumbJsonLd listing={listing} />
      <ListingDetail listing={listing} />
      <BuyerReviews reviews={reviews} />
      {similar.length > 0 && (
        <section
          aria-labelledby="similar"
          className="mx-auto max-w-[1320px] px-5 pt-[clamp(36px,5vw,64px)] pb-10"
        >
          <p className="label-mono flex items-center gap-3 text-primary">
            <span className="inline-block h-px w-[34px] bg-primary" />
            This one sold
          </p>
          <h2 id="similar" className="mt-3 font-heading text-[clamp(28px,4.2vw,48px)]">
            Similar guitars <span className="text-primary">in stock</span>
          </h2>
          <div className="mt-7 grid grid-cols-1 gap-8 sm:grid-cols-2 lg:grid-cols-4 lg:gap-[clamp(20px,2.4vw,32px)]">
            {similar.map((item) => (
              <ListingCard
                key={item.id}
                listing={{
                  id: item.id,
                  title: item.listing_title,
                  condition: item.condition,
                  images: item.images,
                  price: item.price,
                  originalPrice: item.original_price ?? null,
                  currency: item.currency,
                  isReserved: item.is_reserved,
                  reservationBadge: item.reservation_badge,
                }}
              />
            ))}
          </div>
        </section>
      )}
      {brand && (
        <p className="mx-auto max-w-[1320px] px-5 pb-10 text-[15px] text-foreground/70">
          More from this maker:{' '}
          <Link href={brandPath(brand)} className="underline hover:text-primary">
            used {brand} guitars
          </Link>
          {model && (
            <>
              {' · '}
              <Link
                href={modelPath(model.brand, model.model)}
                className="underline hover:text-primary"
              >
                used {model.brand} {model.model} guitars
              </Link>
            </>
          )}
        </p>
      )}
    </>
  );
}

export async function generateMetadata({ params }: PageProps) {
  const { id: segment } = await params;
  const listing = await getListing(listingIdFromParam(segment));
  const siteUrl = getSiteUrl();

  // Bare titles: the root layout's template appends " | Luke's Guitar Shop" once.
  if (!listing) {
    return {
      title: 'Listing not found',
    };
  }

  const description = listingMetaDescription(listing);
  const priceFormatted = formatPrice(listing.price, listing.currency);
  const brand = extractBrand(listing.listing_title);

  return {
    title: listing.listing_title,
    description,
    openGraph: {
      title: `${listing.listing_title} - ${priceFormatted}`,
      description,
      url: `${siteUrl}${listingPath(listing.id, listing.listing_title)}`,
      siteName: "Luke's Guitar Shop",
      images: listing.images.length > 0 ? [
        {
          url: listing.images[0],
          alt: listing.listing_title,
        }
      ] : undefined,
      locale: 'en_US',
      type: 'website',
    },
    twitter: {
      card: 'summary_large_image',
      title: `${listing.listing_title} - ${priceFormatted}`,
      description,
      images: listing.images.length > 0 ? [listing.images[0]] : undefined,
    },
    alternates: {
      canonical: `${siteUrl}${listingPath(listing.id, listing.listing_title)}`,
    },
    // Sold guitars stay indexed: the page says it sold and offers similar ones in stock.
    robots: {
      index: true,
      follow: true,
    },
    // Read by Facebook, Pinterest and others to show price and stock on a shared link.
    other: {
      'product:price:amount': listing.price.toFixed(2),
      'product:price:currency': listing.currency || 'USD',
      'product:availability': isPurchasable(listing) ? 'in stock' : 'out of stock',
      'product:condition': feedCondition(listing.condition),
      ...(brand && { 'product:brand': brand }),
    },
  };
}
