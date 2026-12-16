import { SoldArchive, loadSoldArchive } from './SoldArchive';

export default async function SoldPage() {
  return <SoldArchive listings={await loadSoldArchive()} page={1} />;
}

export const metadata = {
  title: 'Sold guitars',
  description:
    "Every guitar Luke's Guitar Shop has sold, with its photos and the price it went for.",
  alternates: { canonical: '/sold' },
  openGraph: { url: '/sold' },
};
