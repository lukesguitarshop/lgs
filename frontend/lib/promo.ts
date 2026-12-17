/** The running offer for new customers, as GET /promo describes it. */
export interface Promo {
  /** Only present for a signed-in account that can still use it. */
  code: string | null;
  percentOff: number;
  maxAmountOff: number | null;
  /** Last day the code works, shop time: "2027-01-01". */
  lastDay: string;
}

/** Fired on window, with the Promo as its detail, to open the popup on request. */
export const OPEN_PROMO_EVENT = 'lgs:open-promo';

/** Holds the time (ms) until which the popup stays away. */
export const PROMO_SNOOZE_KEY = 'promo_popup_snoozed_until';

const DAY_MS = 24 * 60 * 60 * 1000;
/** Closed it: ask again in a few days. */
export const SNOOZE_CLOSED_MS = 3 * DAY_MS;
/** Signed up through it: no need to ask again while this promo lasts. */
export const SNOOZE_SIGNED_UP_MS = 30 * DAY_MS;

/**
 * Pages the popup must not interrupt: paying, account links from an email, and the
 * admin and seller areas.
 */
const NO_POPUP_PREFIXES = [
  '/checkout',
  '/merch/checkout',
  '/deposit',
  '/order',
  '/review',
  '/verify-email',
  '/reset-password',
  '/impersonate',
  '/admin',
  '/seller',
  '/finances',
  '/deal-finder',
];

const under = (pathname: string, prefix: string) => pathname === prefix || pathname.startsWith(`${prefix}/`);

export function popupAllowedOn(pathname: string): boolean {
  return !NO_POPUP_PREFIXES.some((prefix) => under(pathname, prefix));
}

export function isSnoozed(stored: string | null, now: number): boolean {
  const until = Number(stored);
  return Number.isFinite(until) && until > now;
}

/** "January 1" from "2027-01-01", without the browser's time zone moving the day. */
export function promoEndLabel(lastDay: string, month: 'long' | 'short' = 'long'): string {
  return new Date(`${lastDay}T00:00:00Z`).toLocaleDateString('en-US', { month, day: 'numeric', timeZone: 'UTC' });
}
