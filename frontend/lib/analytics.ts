export const GA_ID = process.env.NEXT_PUBLIC_GA_ID;

// Track page views for SPA navigation
// Uses the global gtag() function defined in the inline script in layout.tsx
export const pageview = (url: string) => {
  if (typeof window !== 'undefined' && window.gtag && GA_ID) {
    const path = window.location.pathname;
    window.gtag('event', 'page_view', {
      page_path: carriesSecret(path) ? path : url,
      page_location: reportableLocation(path),
    });
  }
};

// Track custom events
export const event = (action: string, params?: Record<string, unknown>) => {
  if (typeof window !== 'undefined' && window.gtag) {
    window.gtag('event', action, params);
  }
};

// Specific tracking functions
export const trackLogin = (method: string = 'email') => {
  event('login', { method });
};

export const trackSignUp = (method: string = 'email') => {
  event('sign_up', { method });
};

export const trackAddToCart = (item: {
  id: string;
  name: string;
  price: number;
  currency?: string;
}) => {
  event('add_to_cart', {
    currency: item.currency || 'USD',
    value: item.price,
    items: [{ item_id: item.id, item_name: item.name, price: item.price }],
  });
};

export const trackRemoveFromCart = (item: {
  id: string;
  name: string;
  price: number;
}) => {
  event('remove_from_cart', {
    currency: 'USD',
    value: item.price,
    items: [{ item_id: item.id, item_name: item.name, price: item.price }],
  });
};

export const trackViewItem = (item: {
  id: string;
  name: string;
  price: number;
  currency?: string;
}) => {
  event('view_item', {
    currency: item.currency || 'USD',
    value: item.price,
    items: [{ item_id: item.id, item_name: item.name, price: item.price }],
  });
};

export const trackBeginCheckout = (value: number, currency: string = 'USD') => {
  event('begin_checkout', { currency, value });
};

export const trackPurchase = (orderId: string, value: number, currency: string = 'USD') => {
  event('purchase', { transaction_id: orderId, currency, value });
};

/**
 * Pages whose address carries a one-time secret: a password-reset or email-verification
 * token in the query string, or a sign-in handoff. Analytics must never be sent those.
 */
const SECRET_PATHS = ['/reset-password', '/verify-email', '/impersonate'];

export function carriesSecret(pathname: string | null | undefined): boolean {
  return !!pathname && SECRET_PATHS.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

/** The page address to report: the full one, or just origin and path on a secret page. */
export function reportableLocation(pathname: string | null | undefined): string {
  if (typeof window === 'undefined') return '';
  return carriesSecret(pathname) ? window.location.origin + pathname : window.location.href;
}
