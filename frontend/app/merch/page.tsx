import Link from 'next/link';
import { fetchMerchProducts, formatMerchPrice, merchPriceRange } from '@/lib/merch';

export const metadata = {
  title: 'Merch',
  description: "Shirts and sweatshirts from Luke's Guitar Shop, printed to order and shipped to your door.",
  alternates: { canonical: '/merch' },
  openGraph: { url: '/merch' },
};

/**
 * The merch shelf. Everything here is printed to order by Printful, so nothing is ever
 * out of stock; the list is simply whatever the shop has switched on in the admin.
 */
export default async function MerchPage() {
  const products = await fetchMerchProducts();

  return (
    <div className="mx-auto max-w-[1320px] md:px-5 md:pt-6 md:pb-16">
      <p className="label-mono flex items-center gap-3 text-primary">
        <span className="inline-block h-px w-[34px] bg-primary" />
        Printed to order
      </p>
      <h1 className="mt-3 font-heading text-[clamp(40px,7vw,84px)] leading-[0.92] text-foreground">
        Shop merch
      </h1>
      <p className="mt-4 max-w-[58ch] text-base leading-[1.55] text-foreground/70">
        Shirts and sweatshirts from the shop. Each one is printed when you order it and ships
        straight from the printer, separately from any guitar. Free shipping on US orders.
      </p>

      {products.length === 0 ? (
        <div className="mt-10 border border-foreground/20 px-5 py-10 text-center">
          <p className="font-heading text-2xl text-foreground">Nothing on the shelf yet</p>
          <p className="mt-2 text-foreground/65">Merch is on its way. In the meantime:</p>
          <Link
            href="/#inventory"
            className="font-btn mt-5 inline-flex h-12 items-center justify-center bg-primary px-8 text-[13px] text-primary-foreground transition-colors hover:bg-primary/90"
          >
            Browse guitars
          </Link>
        </div>
      ) : (
        <ul className="mt-8 grid grid-cols-2 gap-x-4 gap-y-8 md:grid-cols-3 md:gap-x-6 lg:grid-cols-4">
          {products.map((product) => (
            <li key={product.id}>
              <Link href={`/merch/${product.id}`} className="group block">
                <div className="photo-panel relative aspect-square overflow-hidden border border-foreground/15">
                  {product.image && (
                    // Printful serves mock-ups from several hosts; a plain img avoids
                    // having to allow-list each one for next/image.
                    // eslint-disable-next-line @next/next/no-img-element
                    <img
                      src={product.image}
                      alt={product.name}
                      loading="lazy"
                      className="absolute inset-0 h-full w-full object-cover transition-transform duration-500 group-hover:scale-[1.03]"
                    />
                  )}
                </div>
                <h2 className="mt-3 text-[15px] font-semibold leading-[1.3] text-pretty text-foreground group-hover:text-primary">
                  {product.name}
                </h2>
                <p className="mt-1.5 flex items-baseline gap-2 font-heading text-[22px] leading-none text-foreground">
                  {product.compareAtPrice != null && (
                    <s className="font-sans text-[15px] font-normal text-foreground/50">
                      <span className="sr-only">Regular price </span>
                      {formatMerchPrice(product.compareAtPrice, product.currency)}
                    </s>
                  )}
                  {merchPriceRange(product)}
                </p>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
