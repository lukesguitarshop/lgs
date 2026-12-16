import { notFound, permanentRedirect } from 'next/navigation';
import { SoldArchive, loadSoldArchive } from '../../SoldArchive';
import { soldPageCount, soldPagePath } from '@/lib/sold-archive';

/**
 * Pages two onward of the sold archive. Each has its own address so that every sold
 * guitar is a plain link away from /sold, for visitors and for search engines alike.
 */

interface PageProps {
  params: Promise<{ page: string }>;
}

// Built the first time each is asked for, then cached like /sold itself.
export function generateStaticParams() {
  return [];
}

function parsePage(segment: string): number | null {
  return /^[1-9]\d{0,3}$/.test(segment) ? Number(segment) : null;
}

export async function generateMetadata({ params }: PageProps) {
  const page = parsePage((await params).page);
  if (page === null) return { title: 'Sold guitars' };
  const path = soldPagePath(page);
  return {
    title: `Sold guitars, page ${page}`,
    description: `Page ${page} of every guitar Luke's Guitar Shop has sold, with its photos and the price it went for.`,
    alternates: { canonical: path },
    openGraph: { url: path },
  };
}

export default async function SoldArchivePage({ params }: PageProps) {
  const page = parsePage((await params).page);
  if (page === null) notFound();
  if (page === 1) permanentRedirect('/sold');

  const listings = await loadSoldArchive();
  if (page > soldPageCount(listings.length)) notFound();

  return <SoldArchive listings={listings} page={page} />;
}
