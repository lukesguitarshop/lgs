'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { Check } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { api } from '@/lib/api';
import { GUITAR_ADDED_EVENT } from '@/lib/cart';
import {
  addToMerchCart,
  formatMerchPrice,
  upsellProducts,
  variantLabel,
  type MerchProduct,
  type MerchVariant,
} from '@/lib/merch';

/** Once someone says no, they are not asked again in this tab. */
const DECLINED_KEY = 'merch_upsell_declined';

/**
 * "Add some merch?" shown right after a guitar goes in the cart: up to three shirts,
 * each with its size picker and its own Add to cart button. Mounted once in the root
 * layout; it opens itself when the guitar cart announces an addition, and stays out of
 * the way when there is no merch on sale or the offer has already been turned down.
 */
export default function MerchUpsellDialog() {
  const [open, setOpen] = useState(false);
  const [products, setProducts] = useState<MerchProduct[]>([]);

  useEffect(() => {
    let cancelled = false;

    const onGuitarAdded = async () => {
      if (sessionStorage.getItem(DECLINED_KEY)) return;
      try {
        const picks = upsellProducts(await api.get<MerchProduct[]>('/merch'));
        if (cancelled || picks.length === 0) return;
        setProducts(picks);
        setOpen(true);
      } catch {
        // No merch to offer is not worth interrupting a guitar purchase over.
      }
    };

    window.addEventListener(GUITAR_ADDED_EVENT, onGuitarAdded);
    return () => {
      cancelled = true;
      window.removeEventListener(GUITAR_ADDED_EVENT, onGuitarAdded);
    };
  }, []);

  const decline = () => {
    sessionStorage.setItem(DECLINED_KEY, '1');
    setOpen(false);
  };

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent className="max-w-2xl">
        <DialogHeader>
          <p className="label-mono text-primary">Added to your cart</p>
          <DialogTitle className="font-heading text-[28px] leading-none">Would you like to add any merch?</DialogTitle>
          <DialogDescription>
            Printed to order and shipped separately from the guitar. Free shipping on US orders.
          </DialogDescription>
        </DialogHeader>

        <ul
          className={`grid gap-4 ${
            products.length === 1 ? 'mx-auto w-full max-w-[220px]' : products.length === 2 ? 'grid-cols-2' : 'grid-cols-2 sm:grid-cols-3'
          }`}
        >
          {products.map((product) => (
            <UpsellItem key={product.id} product={product} />
          ))}
        </ul>

        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button variant="outline" onClick={decline}>
            No thanks
          </Button>
          <Button asChild onClick={() => setOpen(false)}>
            <Link href="/cart">Go to cart</Link>
          </Button>
        </div>
      </DialogContent>
    </Dialog>
  );
}

function UpsellItem({ product }: { product: MerchProduct }) {
  const [variantId, setVariantId] = useState<number | ''>(product.variants.length === 1 ? product.variants[0].id : '');
  const [added, setAdded] = useState(false);
  const [needsSize, setNeedsSize] = useState(false);

  const variant: MerchVariant | undefined = product.variants.find((v) => v.id === variantId);
  const price = variant?.price ?? product.priceFrom;
  const image = variant?.image ?? product.image;
  const oneColor = new Set(product.variants.map((v) => v.color)).size <= 1;

  const add = () => {
    if (!variant) {
      setNeedsSize(true);
      return;
    }
    addToMerchCart({
      variantId: variant.id,
      productId: product.id,
      name: product.name,
      label: variantLabel(variant),
      price: variant.price,
      currency: variant.currency,
      image: variant.image ?? product.image,
      quantity: 1,
    });
    setAdded(true);
  };

  return (
    <li className="flex min-w-0 flex-col">
      <div className="photo-panel relative aspect-square overflow-hidden border border-foreground/15">
        {image && (
          // eslint-disable-next-line @next/next/no-img-element
          <img src={image} alt={product.name} className="absolute inset-0 h-full w-full object-cover" />
        )}
      </div>
      <p className="mt-2 text-[14px] font-semibold leading-[1.3] text-foreground">{product.name}</p>
      <p className="mt-1 flex items-baseline gap-2">
        {product.compareAtPrice != null && product.compareAtPrice > price && (
          <s className="text-[15px] text-foreground/50">
            <span className="sr-only">Regular price </span>
            {formatMerchPrice(product.compareAtPrice, product.currency)}
          </s>
        )}
        <span className="font-heading text-[22px] leading-none text-primary">
          {formatMerchPrice(price, product.currency)}
        </span>
      </p>

      <div className="mt-auto pt-3">
        {product.variants.length > 1 && (
          <select
            aria-label={`${oneColor ? 'Size' : 'Colour and size'} for ${product.name}`}
            value={variantId}
            onChange={(e) => {
              setVariantId(e.target.value ? Number(e.target.value) : '');
              setNeedsSize(false);
              setAdded(false);
            }}
            className={`mb-2 h-11 w-full border bg-background px-2 text-sm text-foreground focus-visible:border-primary focus-visible:outline-none ${
              needsSize ? 'border-destructive' : 'border-foreground/25'
            }`}
          >
            <option value="">{oneColor ? 'Choose a size' : 'Colour and size'}</option>
            {product.variants.map((v) => (
              <option key={v.id} value={v.id}>
                {oneColor ? v.size : variantLabel(v)}
              </option>
            ))}
          </select>
        )}
        {needsSize && <p className="mb-2 text-[13px] text-destructive">Pick a size first.</p>}
        <Button className="w-full" onClick={add} disabled={added}>
          {added ? (
            <>
              <Check className="mr-2 h-4 w-4" /> Added
            </>
          ) : (
            'Add to cart'
          )}
        </Button>
      </div>
    </li>
  );
}
