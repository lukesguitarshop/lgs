import { describe, expect, it } from 'vitest';
import {
  MAX_MERCH_QUANTITY,
  colorsOf,
  countMerchItems,
  deliveryEstimate,
  formatMerchPrice,
  merchPriceRange,
  merchSubtotal,
  mergeIntoCart,
  sizesFor,
  variantLabel,
  upsellProducts,
  type MerchCartItem,
  type MerchProduct,
  type MerchVariant,
} from './merch';

const line = (variantId: number, quantity: number, price = 29): MerchCartItem => ({
  variantId,
  productId: 'p1',
  name: 'Logo Tee',
  label: 'Black / M',
  price,
  currency: 'USD',
  image: null,
  quantity,
});

const variant = (id: number, color: string, size: string, price = 29): MerchVariant => ({
  id,
  color,
  size,
  price,
  currency: 'USD',
  image: null,
});

describe('merch cart', () => {
  it('adds a new size as its own line', () => {
    const cart = mergeIntoCart([line(1, 1)], line(2, 1));
    expect(cart.map((item) => [item.variantId, item.quantity])).toEqual([[1, 1], [2, 1]]);
  });

  it('adds to the quantity when the same size is added again', () => {
    const cart = mergeIntoCart([line(1, 2), line(2, 1)], line(1, 3));
    expect(cart.map((item) => [item.variantId, item.quantity])).toEqual([[1, 5], [2, 1]]);
  });

  it('never lets one line pass the maximum', () => {
    expect(mergeIntoCart([line(1, 9)], line(1, 9))[0].quantity).toBe(MAX_MERCH_QUANTITY);
    expect(mergeIntoCart([], line(1, 500))[0].quantity).toBe(MAX_MERCH_QUANTITY);
  });

  it('treats a nonsense quantity as one', () => {
    expect(mergeIntoCart([], line(1, 0))[0].quantity).toBe(1);
    expect(mergeIntoCart([], line(1, Number.NaN))[0].quantity).toBe(1);
  });

  it('counts shirts, not lines', () => {
    expect(countMerchItems([line(1, 2), line(2, 3)])).toBe(5);
    expect(countMerchItems([])).toBe(0);
  });

  it('adds up in whole cents', () => {
    expect(merchSubtotal([line(1, 3, 19.99)])).toBe(59.97);
    expect(merchSubtotal([line(1, 2, 29), line(2, 1, 44.5)])).toBe(102.5);
  });
});

describe('merch product helpers', () => {
  const product = {
    variants: [
      variant(1, 'Black', 'S'),
      variant(2, 'Black', 'M'),
      variant(3, 'White', 'M'),
      variant(4, 'Black', '2XL', 31),
    ],
  };

  it('lists each colour once, in the order given', () => {
    expect(colorsOf(product)).toEqual(['Black', 'White']);
  });

  it('lists the sizes of one colour in the order given', () => {
    expect(sizesFor(product, 'Black').map((v) => v.size)).toEqual(['S', 'M', '2XL']);
    expect(sizesFor(product, 'Green')).toEqual([]);
  });

  it('labels a variant from whichever parts it has', () => {
    expect(variantLabel({ color: 'Black', size: 'M' })).toBe('Black / M');
    expect(variantLabel({ color: '', size: 'M' })).toBe('M');
    expect(variantLabel({ color: 'Black', size: '' })).toBe('Black');
  });

  it('shows one price, or a range when sizes differ', () => {
    expect(merchPriceRange({ priceFrom: 29, priceTo: 29, currency: 'USD' })).toBe('$29');
    expect(merchPriceRange({ priceFrom: 29, priceTo: 31.5, currency: 'USD' })).toBe('$29 – $31.50');
  });

  it('prints cents only when there are some', () => {
    expect(formatMerchPrice(29)).toBe('$29');
    expect(formatMerchPrice(4.69)).toBe('$4.69');
    expect(formatMerchPrice(28.5)).toBe('$28.50');
  });

  it('describes the delivery window', () => {
    expect(deliveryEstimate(4, 7)).toBe('4–7 business days');
    expect(deliveryEstimate(5, 5)).toBe('5 business days');
    expect(deliveryEstimate(null, 6)).toBe('6 business days');
    expect(deliveryEstimate(null, null)).toBeNull();
  });
});

describe('upsellProducts', () => {
  const product = (id: string, compareAtPrice?: number, variants = 1): MerchProduct => ({
    id,
    name: id,
    description: null,
    image: null,
    priceFrom: 20,
    priceTo: 20,
    compareAtPrice,
    currency: 'USD',
    variants: Array.from({ length: variants }, (_, i) => ({
      id: i + 1, size: 'M', color: 'White', price: 20, currency: 'USD', image: null,
    })),
  });

  it('offers three at most, marked-down ones first', () => {
    const picks = upsellProducts([product('a'), product('b', 30), product('c'), product('d', 28)]);
    expect(picks.map((p) => p.id)).toEqual(['b', 'd', 'a']);
  });

  it('leaves out anything with nothing to buy', () => {
    expect(upsellProducts([product('a', 30, 0)])).toEqual([]);
  });
});
