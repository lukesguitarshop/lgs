import SearchClient from './components/SearchClient';
import Hero from './components/home/Hero';
import { type FeaturedListing } from './components/home/FeaturedGuitar';
import TrustBar from './components/home/TrustBar';
import About from './components/home/About';
import SoldStrip, { type SoldStripListing } from './components/home/SoldStrip';
import ContactCta from './components/home/ContactCta';
import TermsGrid from './components/home/TermsGrid';
import { getShopStats } from './components/home/shopStats';
import { CATALOG_TTL, LIVE_TTL, readApi, readApiList } from '@/lib/server-fetch';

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
}

/**
 * The featured guitar, or null when nothing is featured. A failure here costs the hero its
 * featured slot rather than the page.
 */
async function getFeaturedListing(): Promise<FeaturedListing | null> {
  try {
    return await readApi<FeaturedListing>('/listings/featured', { revalidate: LIVE_TTL });
  } catch (error) {
    console.error('Error fetching featured listing:', error);
    return null;
  }
}

/**
 * The page is built once and shared by every visitor for five minutes, so nothing here may
 * depend on who is asking or on the address: reading searchParams would put it back to
 * rendering for every visit. SearchClient reads the filters in the browser instead.
 */
export default async function HomePage() {
  const [listings, soldListings, featured] = await Promise.all([
    readApiList<Listing>('/listings', { revalidate: LIVE_TTL }),
    // The archive backs both the sold strip and the "sold" figure in the hero card.
    readApiList<SoldStripListing>('/listings/sold', { revalidate: CATALOG_TTL }),
    getFeaturedListing(),
  ]);
  const stats = await getShopStats(soldListings.length);

  return (
    <>
      <Hero stats={stats} featured={featured} />
      <TrustBar />
      <SearchClient initialListings={listings} />
      <About stats={stats} />
      <SoldStrip listings={soldListings.slice(0, 8)} totalSold={soldListings.length} />
      <ContactCta />
      <TermsGrid />
    </>
  );
}

// `absolute` opts out of the layout's "%s | Luke's Guitar Shop" template, which would
// otherwise append the brand to a title that already leads with it. Google shows about
// 60 characters of a title and 155 of a description, so both stay inside that.
export const metadata = {
  title: {
    absolute: "Luke's Guitar Shop | Used & Vintage Guitars, Free Shipping",
  },
  alternates: { canonical: '/' },
  description:
    "Hand-picked used Fender, Gibson and PRS guitars from a one-person Ohio shop. 14+ photos of the exact guitar, every flaw disclosed, free insured shipping.",
};
