import { describe, expect, it } from 'vitest';
import { toLocalDateInput } from './format';

describe('toLocalDateInput', () => {
  it('uses the local calendar day, not the UTC one', () => {
    // 11:30 PM local: in any US time zone the UTC day is already the 2nd.
    expect(toLocalDateInput(new Date(2026, 11, 1, 23, 30))).toBe('2026-12-01');
  });

  it('zero-pads month and day', () => {
    expect(toLocalDateInput(new Date(2026, 0, 5, 0, 15))).toBe('2026-01-05');
  });
});
