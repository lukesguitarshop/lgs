'use client';

import { useMemo, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Check, Minus, Plus } from 'lucide-react';
import {
  MAX_MERCH_QUANTITY,
  addToMerchCart,
  colorsOf,
  formatMerchPrice,
  sizesFor,
  variantLabel,
  type MerchProduct,
} from '@/lib/merch';
import { cn } from '@/lib/utils';

const optionClass =
  'min-h-11 min-w-11 cursor-pointer border-[1.5px] px-3.5 text-sm font-semibold transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring focus-visible:ring-offset-2';

/** One merch product: pick a colour and a size, choose how many, add to cart. */
export default function MerchDetail({ product }: { product: MerchProduct }) {
  const colors = useMemo(() => colorsOf(product), [product]);
  const [color, setColor] = useState(colors[0] ?? '');
  const sizes = useMemo(() => sizesFor(product, color), [product, color]);
  // No size is pre-picked when there is a choice: a guessed size is a returned shirt.
  const [variantId, setVariantId] = useState<number | null>(sizes.length === 1 ? sizes[0].id : null);
  const [quantity, setQuantity] = useState(1);
  const [added, setAdded] = useState(false);
  const [needsSize, setNeedsSize] = useState(false);

  const variant = sizes.find((v) => v.id === variantId) ?? null;
  const image = variant?.image ?? sizes[0]?.image ?? product.image;
  const price = variant?.price ?? sizes[0]?.price ?? product.priceFrom;

  const chooseColor = (next: string) => {
    setColor(next);
    const nextSizes = sizesFor(product, next);
    // Keep the size the shopper already chose when the new colour comes in it.
    const sameSize = variant ? nextSizes.find((v) => v.size === variant.size) : undefined;
    setVariantId(sameSize?.id ?? (nextSizes.length === 1 ? nextSizes[0].id : null));
    setAdded(false);
  };

  const addToCart = () => {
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
      quantity,
    });
    setAdded(true);
  };

  return (
    <div className="mx-auto max-w-5xl md:px-5 md:pt-4 md:pb-16">
      <Link href="/merch" className="inline-flex items-center gap-2 text-sm text-foreground/65 hover:text-primary">
        <ArrowLeft className="h-4 w-4" />
        All merch
      </Link>

      <div className="mt-5 grid gap-7 md:grid-cols-2 md:gap-10">
        <div className="photo-panel relative aspect-square overflow-hidden border border-foreground/15">
          {image && (
            // eslint-disable-next-line @next/next/no-img-element
            <img src={image} alt={`${product.name}${color ? ` in ${color}` : ''}`} className="absolute inset-0 h-full w-full object-cover" />
          )}
        </div>

        <div className="min-w-0">
          <p className="label-mono text-primary">Printed to order</p>
          <h1 className="mt-2 font-heading text-[clamp(32px,5vw,52px)] leading-[0.98] text-foreground">
            {product.name}
          </h1>
          <p className="mt-3 flex items-baseline gap-3 font-heading text-[30px] leading-none text-foreground">
            {product.compareAtPrice != null && product.compareAtPrice > price && (
              <s className="font-sans text-[20px] font-normal text-foreground/50">
                <span className="sr-only">Regular price </span>
                {formatMerchPrice(product.compareAtPrice, product.currency)}
              </s>
            )}
            {formatMerchPrice(price, product.currency)}
          </p>

          {colors.length > 1 && (
            <fieldset className="mt-7">
              <legend className="label-mono text-foreground/60">
                Colour <span className="text-foreground">· {color}</span>
              </legend>
              <div className="mt-3 flex flex-wrap gap-2">
                {colors.map((option) => (
                  <button
                    key={option}
                    type="button"
                    aria-pressed={option === color}
                    onClick={() => chooseColor(option)}
                    className={cn(
                      optionClass,
                      option === color
                        ? 'border-primary bg-primary/6 text-foreground'
                        : 'border-foreground/25 text-foreground/75 hover:border-foreground'
                    )}
                  >
                    {option}
                  </button>
                ))}
              </div>
            </fieldset>
          )}

          {sizes.some((v) => v.size) && (
            <fieldset className="mt-6">
              <legend className={cn('label-mono', needsSize && !variant ? 'text-primary' : 'text-foreground/60')}>
                {needsSize && !variant ? 'Pick a size' : 'Size'}
              </legend>
              <div className="mt-3 flex flex-wrap gap-2">
                {sizes.map((option) => (
                  <button
                    key={option.id}
                    type="button"
                    aria-pressed={option.id === variantId}
                    onClick={() => {
                      setVariantId(option.id);
                      setNeedsSize(false);
                      setAdded(false);
                    }}
                    className={cn(
                      optionClass,
                      option.id === variantId
                        ? 'border-primary bg-primary text-primary-foreground'
                        : 'border-foreground/25 text-foreground/75 hover:border-foreground'
                    )}
                  >
                    {option.size || 'One size'}
                  </button>
                ))}
              </div>
            </fieldset>
          )}

          <div className="mt-6">
            <p className="label-mono text-foreground/60">Quantity</p>
            <div className="mt-3 inline-flex items-center border-[1.5px] border-foreground/25">
              <button
                type="button"
                aria-label="One fewer"
                disabled={quantity <= 1}
                onClick={() => setQuantity((q) => Math.max(1, q - 1))}
                className="flex h-11 w-11 cursor-pointer items-center justify-center text-foreground disabled:cursor-not-allowed disabled:opacity-35"
              >
                <Minus className="h-4 w-4" />
              </button>
              <span aria-live="polite" className="w-10 text-center text-base font-semibold tabular-nums">
                {quantity}
              </span>
              <button
                type="button"
                aria-label="One more"
                disabled={quantity >= MAX_MERCH_QUANTITY}
                onClick={() => setQuantity((q) => Math.min(MAX_MERCH_QUANTITY, q + 1))}
                className="flex h-11 w-11 cursor-pointer items-center justify-center text-foreground disabled:cursor-not-allowed disabled:opacity-35"
              >
                <Plus className="h-4 w-4" />
              </button>
            </div>
          </div>

          <button
            type="button"
            onClick={addToCart}
            className="font-btn mt-7 flex h-12 w-full cursor-pointer items-center justify-center gap-2 bg-primary text-[13px] text-primary-foreground transition-colors hover:bg-primary/90 md:max-w-sm"
          >
            Add to cart
          </button>

          {added && (
            <p role="status" className="mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm text-foreground">
              <span className="inline-flex items-center gap-1.5 font-semibold">
                <Check className="h-4 w-4 text-primary" />
                Added to your cart.
              </span>
              <Link href="/cart" className="text-primary underline underline-offset-4">
                View cart
              </Link>
            </p>
          )}

          {product.description && (
            <p className="mt-8 max-w-[60ch] whitespace-pre-line text-base leading-[1.6] text-foreground/78">
              {product.description}
            </p>
          )}

          <ul className="mt-8 space-y-2 border-t border-foreground/15 pt-5 text-sm leading-[1.5] text-foreground/65">
            <li>Printed when you order it, so allow a few days before it ships.</li>
            <li>Free shipping on US orders. Ships from the printer, separately from any guitar.</li>
            <li>Made to order, so we can&apos;t take it back for a change of mind. If it arrives damaged or misprinted, we&apos;ll replace it.</li>
          </ul>
        </div>
      </div>
    </div>
  );
}
