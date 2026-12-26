import type { Metadata } from 'next';
import { notFound } from 'next/navigation';
import { fetchMerchProduct, merchPriceRange } from '@/lib/merch';
import MerchDetail from '@/components/merch/MerchDetail';

type Params = { params: Promise<{ id: string }> };

// No page is built up front; each is built the first time it is asked for and then
// served from the cache. Without this Next renders it again for every visit.
export function generateStaticParams() {
  return [];
}

export async function generateMetadata({ params }: Params): Promise<Metadata> {
  const { id } = await params;
  const product = await fetchMerchProduct(id);
  if (!product) return { title: 'Merch' };

  const description =
    product.description?.trim() ||
    `${product.name} from Luke's Guitar Shop, ${merchPriceRange(product)}. Printed to order.`;
  return {
    title: product.name,
    description,
    alternates: { canonical: `/merch/${product.id}` },
    openGraph: {
      url: `/merch/${product.id}`,
      title: product.name,
      description,
      images: product.image ? [product.image] : undefined,
    },
  };
}

export default async function MerchProductPage({ params }: Params) {
  const { id } = await params;
  const product = await fetchMerchProduct(id);
  if (!product || product.variants.length === 0) notFound();

  return <MerchDetail product={product} />;
}
