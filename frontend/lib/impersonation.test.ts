import { describe, expect, it } from 'vitest';
import { safeImpersonationDestination } from './impersonation';

const origin = 'https://lukesguitarshop.com';

describe('safeImpersonationDestination', () => {
  it('keeps a path on this site, with its query and hash', () => {
    expect(safeImpersonationDestination('/cart?x=1#top', origin)).toBe('/cart?x=1#top');
  });

  it('falls back to the profile page when nothing was asked for', () => {
    expect(safeImpersonationDestination(undefined, origin)).toBe('/profile');
  });

  it.each([
    'javascript:alert(1)',
    'https://evil.example/',
    '//evil.example/',
    '/' + String.fromCharCode(92) + 'evil.example/',
    'data:text/html,<script>alert(1)</script>',
  ])('refuses %s', (next) => {
    expect(safeImpersonationDestination(next, origin)).toBe('/profile');
  });
});
