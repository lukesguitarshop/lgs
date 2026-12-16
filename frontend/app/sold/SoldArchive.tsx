import SoldSearchClient from '../components/SoldSearchClient';
import {
  newestFirst,
  slimSold,
  soldPageCount,
  soldPageOf,
  type SoldListing,
} from '@/lib/sold-archive';

/**
 * One request for the whole archive, cached, and shared by every page of it. Only the
 * guitars on the page being shown are sent to the browser; search and filters fetch the
 * rest themselves the first time they are used.
 */
export async function loadSoldArchive(): Promise<SoldListing[]> {
  try {
    const apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5000/api';
    // The sold archive only changes when something sells, so it is cached rather than fetched
    // per visitor. Every page view inside that window costs no API call at all.
    const res = await fetch(`${apiBaseUrl}/listings/sold`, {
      next: { revalidate: 300 },
    });

    if (!res.ok) {
      console.error('Failed to fetch sold listings:', res.status, res.statusText);
      return [];
    }

    return newestFirst((await res.json()) as SoldListing[]);
  } catch (error) {
    console.error('Error fetching sold listings:', error);
    return [];
  }
}

export function SoldArchive({ listings, page }: { listings: SoldListing[]; page: number }) {
  const conditions = Array.from(
    new Set(listings.map((l) => l.condition).filter((c): c is string => Boolean(c))),
  ).sort();

  // No Suspense boundary: the client component reads no async values, and wrapping it made
  // React stream a second copy of the whole grid into a hidden div.
  return (
    <div className="container mx-auto md:px-4 md:py-8">
      <SoldSearchClient
        pageListings={soldPageOf(listings, page).map(slimSold)}
        page={page}
        totalPages={soldPageCount(listings.length)}
        totalCount={listings.length}
        conditions={conditions}
      />
    </div>
  );
}
