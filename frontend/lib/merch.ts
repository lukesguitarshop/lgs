// Merch: print-on-demand shirts and sweatshirts, printed and shipped by Printful.
//
// Merch keeps its own cart, separate from the guitar cart in lib/cart.ts, because the
// two are different kinds of thing: a guitar is one of a kind and ships free from the
// shop; a shirt has a size and a quantity, charges shipping, and ships from the printer.
// They are paid for in separate checkouts and arrive as separate orders.

export interface MerchVariant {
  /** Printful's variant id. This is what the cart and the checkout name. */
  id: number;
  size: string;
  color: string;
  price: number;
  currency: string;
  image: string | null;
}

export interface MerchProduct {
  id: string;
  name: string;
  description: string | null;
  image: string | null;
  priceFrom: number;
  priceTo: number;
  /** The usual price, only present when it is higher than what the item sells for now. */
  compareAtPrice?: number | null;
  currency: string;
  variants: MerchVariant[];
}

export interface MerchCartItem {
  variantId: number;
  productId: string;
  name: string;
  /** "Black / M" */
  label: string;
  /** Shown in the cart only. What is charged is always priced again by the server. */
  price: number;
  currency: string;
  image: string | null;
  quantity: number;
}

export interface MerchQuote {
  lines: { variantId: number; title: string; unitPrice: number; quantity: number; lineTotal: number }[];
  subtotal: number;
  shipping: number;
  shippingName: string;
  minDeliveryDays: number | null;
  maxDeliveryDays: number | null;
  total: number;
  currency: string;
}

/** Mirrors MerchRules.MaxQuantityPerLine on the API, which is what actually enforces it. */
export const MAX_MERCH_QUANTITY = 10;

const MERCH_CART_KEY = 'merch_cart';

const clampQuantity = (quantity: number) =>
  Math.min(MAX_MERCH_QUANTITY, Math.max(1, Math.floor(Number(quantity)) || 1));

function isCartItem(value: unknown): value is MerchCartItem {
  if (!value || typeof value !== 'object') return false;
  const item = value as Record<string, unknown>;
  return (
    typeof item.variantId === 'number' &&
    typeof item.productId === 'string' &&
    typeof item.name === 'string' &&
    typeof item.price === 'number'
  );
}

export function getMerchCart(): MerchCartItem[] {
  if (typeof window === 'undefined') return [];
  try {
    const parsed: unknown = JSON.parse(localStorage.getItem(MERCH_CART_KEY) || '[]');
    if (!Array.isArray(parsed)) return [];
    return parsed.filter(isCartItem).map((item) => ({ ...item, quantity: clampQuantity(item.quantity) }));
  } catch {
    return [];
  }
}

function saveMerchCart(items: MerchCartItem[]): void {
  localStorage.setItem(MERCH_CART_KEY, JSON.stringify(items));
  // The same event the guitar cart fires, so the header badge and the cart page follow.
  window.dispatchEvent(new Event('cartUpdated'));
}

/** Adds to the quantity when that size and colour is already in the cart. */
export function addToMerchCart(item: MerchCartItem): void {
  saveMerchCart(mergeIntoCart(getMerchCart(), item));
}

export function mergeIntoCart(cart: MerchCartItem[], item: MerchCartItem): MerchCartItem[] {
  const existing = cart.find((line) => line.variantId === item.variantId);
  if (!existing) return [...cart, { ...item, quantity: clampQuantity(item.quantity) }];
  return cart.map((line) =>
    line.variantId === item.variantId
      ? { ...line, quantity: clampQuantity(line.quantity + item.quantity) }
      : line
  );
}

export function setMerchQuantity(variantId: number, quantity: number): void {
  saveMerchCart(
    getMerchCart().map((line) =>
      line.variantId === variantId ? { ...line, quantity: clampQuantity(quantity) } : line
    )
  );
}

export function removeFromMerchCart(variantId: number): void {
  saveMerchCart(getMerchCart().filter((line) => line.variantId !== variantId));
}

export function clearMerchCart(): void {
  if (typeof window === 'undefined') return;
  localStorage.removeItem(MERCH_CART_KEY);
  window.dispatchEvent(new Event('cartUpdated'));
}

/** How many shirts, not how many lines: two mediums count as two in the header badge. */
export function countMerchItems(cart: MerchCartItem[]): number {
  return cart.reduce((sum, line) => sum + line.quantity, 0);
}

export function getMerchCartCount(): number {
  return countMerchItems(getMerchCart());
}

export function merchSubtotal(cart: MerchCartItem[]): number {
  // Whole cents, so three $19.99 shirts come to $59.97 and not $59.970000000000006.
  return cart.reduce((sum, line) => sum + Math.round(line.price * 100) * line.quantity, 0) / 100;
}

export function variantLabel(variant: Pick<MerchVariant, 'color' | 'size'>): string {
  return [variant.color, variant.size].filter((part) => part && part.trim()).join(' / ');
}

/** The distinct colours of a product, in the order the API lists them. */
export function colorsOf(product: Pick<MerchProduct, 'variants'>): string[] {
  return [...new Set(product.variants.map((variant) => variant.color))];
}

/** The sizes a colour comes in, in the API's order (which is S, M, L…, not alphabetical). */
export function sizesFor(product: Pick<MerchProduct, 'variants'>, color: string): MerchVariant[] {
  return product.variants.filter((variant) => variant.color === color);
}

/** "$29" for one price, "$29 – $33" when sizes are priced differently. */
export function merchPriceRange(product: Pick<MerchProduct, 'priceFrom' | 'priceTo' | 'currency'>): string {
  const from = formatMerchPrice(product.priceFrom, product.currency);
  return product.priceTo > product.priceFrom
    ? `${from} – ${formatMerchPrice(product.priceTo, product.currency)}`
    : from;
}

/** How many items the "add some merch?" offer shows after a guitar goes in the cart. */
export const UPSELL_LIMIT = 3;

/** The items to offer: ones with a marked-down price first, then the rest, three at most. */
export function upsellProducts(products: MerchProduct[]): MerchProduct[] {
  const buyable = products.filter((product) => product.variants.length > 0);
  const onSale = buyable.filter((product) => product.compareAtPrice != null);
  const rest = buyable.filter((product) => product.compareAtPrice == null);
  return [...onSale, ...rest].slice(0, UPSELL_LIMIT);
}

/** Cents only when there are some: "$29", "$28.50". */
export function formatMerchPrice(amount: number, currency: string = 'USD'): string {
  const whole = Math.round(amount * 100) % 100 === 0;
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: currency || 'USD',
    minimumFractionDigits: whole ? 0 : 2,
    maximumFractionDigits: 2,
  }).format(amount);
}

/** "4–7 business days", "5 business days", or nothing when the carrier gave no estimate. */
export function deliveryEstimate(min: number | null, max: number | null): string | null {
  const low = min ?? max;
  const high = max ?? min;
  if (!low || !high) return null;
  return low === high ? `${low} business days` : `${low}–${high} business days`;
}

function apiBaseUrl(): string {
  return process.env.NEXT_PUBLIC_API_BASE_URL || 'https://guitar-price-api.fly.dev/api';
}

/** Server-side: everything on sale. Empty when the API is down, so the page still renders. */
export async function fetchMerchProducts(): Promise<MerchProduct[]> {
  try {
    const res = await fetch(`${apiBaseUrl()}/merch`, { next: { revalidate: 60 } });
    return res.ok ? await res.json() : [];
  } catch {
    return [];
  }
}

/** Server-side: one product, or null when it is not on sale (or the API is down). */
export async function fetchMerchProduct(id: string): Promise<MerchProduct | null> {
  try {
    const res = await fetch(`${apiBaseUrl()}/merch/${encodeURIComponent(id)}`, { next: { revalidate: 60 } });
    return res.ok ? await res.json() : null;
  } catch {
    return null;
  }
}
