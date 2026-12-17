import { describe, expect, it } from 'vitest';
import { isSnoozed, popupAllowedOn, promoEndLabel } from './promo';

describe('popupAllowedOn', () => {
  it.each(['/', '/listing/abc', '/cart', '/sold', '/reviews', '/merch'])('allows %s', (path) => {
    expect(popupAllowedOn(path)).toBe(true);
  });

  it.each(['/checkout', '/checkout/success', '/merch/checkout', '/verify-email', '/admin/users', '/review/abc'])(
    'stays off %s',
    (path) => {
      expect(popupAllowedOn(path)).toBe(false);
    }
  );
});

describe('isSnoozed', () => {
  it('is snoozed until the stored time passes', () => {
    expect(isSnoozed('2000', 1000)).toBe(true);
    expect(isSnoozed('2000', 2000)).toBe(false);
  });

  it('is not snoozed when nothing usable is stored', () => {
    expect(isSnoozed(null, 1000)).toBe(false);
    expect(isSnoozed('nonsense', 1000)).toBe(false);
  });
});

describe('promoEndLabel', () => {
  it('names the day itself, whatever the time zone', () => {
    expect(promoEndLabel('2027-01-01')).toBe('January 1');
    expect(promoEndLabel('2027-01-01', 'short')).toBe('Jan 1');
  });
});
