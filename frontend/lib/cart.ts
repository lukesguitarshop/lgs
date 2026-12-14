// Cart utility functions for localStorage-based cart management

import { api, ApiError } from '@/lib/api';

export interface CartItem {
  id: string;
  title: string;
  /**
   * What this line actually costs. For a reservation-backed item this is the
   * balance due, always computed server-side — never derived in the browser.
   */
  price: number;
  currency: string;
  image: string;
  isLocked?: boolean;
  offerId?: string;

  // Reservation-backed lines only, used to show the credit breakdown.
  reservationId?: string;
  /** Full agreed price before credits. */
  agreedPrice?: number;
  depositPaid?: number;
  depositPaidAt?: string | null;
  tradeInCredit?: number;
}

const CART_KEY = 'cart';

/** Fired when a guitar newly goes into the cart. The merch offer listens for it. */
export const GUITAR_ADDED_EVENT = 'guitarAddedToCart';

/**
 * Get cart items from localStorage
 */
export function getCart(): CartItem[] {
  if (typeof window === 'undefined') return [];

  const cart = localStorage.getItem(CART_KEY);
  if (!cart) return [];

  try {
    return JSON.parse(cart);
  } catch {
    return [];
  }
}

/**
 * Add an item to the cart
 */
export function addToCart(item: CartItem): void {
  const cart = getCart();

  // Check if item already exists in cart
  const existingIndex = cart.findIndex((i) => i.id === item.id);
  if (existingIndex === -1) {
    cart.push(item);
    localStorage.setItem(CART_KEY, JSON.stringify(cart));

    // Dispatch event so components can react to cart updates
    window.dispatchEvent(new Event('cartUpdated'));
    window.dispatchEvent(new Event(GUITAR_ADDED_EVENT));
  }
}

/**
 * Remove an item from the cart by ID.
 * Returns false when the item is locked (accepted offer or paid deposit) and
 * therefore cannot be removed by the customer.
 */
export function removeFromCart(itemId: string): boolean {
  const cart = getCart();
  const item = cart.find((i) => i.id === itemId);

  // Prevent removal of locked items (from accepted offers)
  if (item?.isLocked) {
    return false;
  }

  const updatedCart = cart.filter((i) => i.id !== itemId);
  localStorage.setItem(CART_KEY, JSON.stringify(updatedCart));

  // Dispatch event so components can react to cart updates
  window.dispatchEvent(new Event('cartUpdated'));
  return true;
}

/**
 * Clear all items from the cart
 */
export function clearCart(): void {
  localStorage.removeItem(CART_KEY);

  // Dispatch event so components can react to cart updates
  window.dispatchEvent(new Event('cartUpdated'));
}

/**
 * Drop cart items whose listing is no longer for sale (sold or taken down).
 *
 * The cart lives in this browser, and only the success page on the device that paid
 * clears it. A guitar bought on another device, in person, or by someone else would
 * otherwise sit in the cart until the customer removed it by hand.
 *
 * Only a definite answer removes an item: a listing that is gone (404) or disabled.
 * A network failure leaves the cart alone.
 */
export async function pruneUnavailableCartItems(): Promise<void> {
  const cart = getCart();
  if (cart.length === 0) return;

  const checks = await Promise.all(
    cart.map(async (item) => {
      try {
        const listing = await api.get<{ disabled?: boolean }>(`/listings/${item.id}`);
        return listing?.disabled === true;
      } catch (error) {
        return error instanceof ApiError && error.status === 404;
      }
    })
  );

  const goneIds = new Set(cart.filter((_, i) => checks[i]).map((item) => item.id));
  if (goneIds.size === 0) return;

  // Re-read: the cart may have changed while the checks were in flight.
  const remaining = getCart().filter((item) => !goneIds.has(item.id));
  localStorage.setItem(CART_KEY, JSON.stringify(remaining));
  window.dispatchEvent(new Event('cartUpdated'));
}

/**
 * Get the number of items in the cart
 */
export function getCartCount(): number {
  return getCart().length;
}

/**
 * Calculate the total price of all items in the cart
 */
export function getCartTotal(): { total: number; currency: string } {
  const cart = getCart();

  if (cart.length === 0) {
    return { total: 0, currency: 'USD' };
  }

  const total = cart.reduce((sum, item) => sum + item.price, 0);
  const currency = cart[0].currency || 'USD';

  return { total, currency };
}

/**
 * Check if an item is in the cart
 */
export function isInCart(itemId: string): boolean {
  const cart = getCart();
  return cart.some((item) => item.id === itemId);
}

/**
 * Trigger a refresh of pending cart items (from accepted offers)
 * This dispatches an event that Header listens to
 */
export function refreshPendingCart(): void {
  if (typeof window === 'undefined') return;
  window.dispatchEvent(new Event('pendingCartUpdated'));
}
