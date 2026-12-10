import { describe, expect, it } from 'vitest';
import { landingClues, shouldReport } from './visit-source';

const OWN = 'lukesguitarshop.com';

describe('landingClues', () => {
  it('reads the tag a bio link carries', () => {
    expect(landingClues('?from=tiktok', '', OWN).tag).toBe('tiktok');
    expect(landingClues('?utm_source=instagram&utm_medium=social', '', OWN).tag).toBe('instagram');
  });

  it('prefers from= over utm_source', () => {
    expect(landingClues('?utm_source=x&from=youtube', '', OWN).tag).toBe('youtube');
  });

  it("ignores the site's own ?from= values", () => {
    expect(landingClues('?from=listing', '', OWN).tag).toBeNull();
    expect(landingClues('?from=admin', '', OWN).tag).toBeNull();
  });

  it('notices a click id the platform added', () => {
    expect(landingClues('?fbclid=abc123', '', OWN).clickId).toBe('fbclid');
    expect(landingClues('?q=strat', '', OWN).clickId).toBeNull();
  });

  it('keeps only the origin of the referring page', () => {
    expect(landingClues('', 'https://www.tiktok.com/@someone/video/1?x=y', OWN).referrer).toBe(
      'https://www.tiktok.com/',
    );
  });

  it('keeps an Android app referrer', () => {
    expect(landingClues('', 'android-app://com.instagram.android/', OWN).referrer).toBe(
      'android-app://com.instagram.android/',
    );
  });

  it("drops the shop's own pages and unreadable referrers", () => {
    expect(landingClues('', 'https://lukesguitarshop.com/listing/1', OWN).referrer).toBeNull();
    expect(landingClues('', 'nonsense', OWN).referrer).toBeNull();
  });
});

describe('shouldReport', () => {
  const none = { tag: null, referrer: null, clickId: null };

  it('reports the first landing of a session, whatever it is', () => {
    expect(shouldReport(none, null)).toBe(true);
  });

  it('stays quiet for the rest of the session', () => {
    expect(shouldReport(none, '')).toBe(false);
    expect(shouldReport({ ...none, referrer: 'https://checkout.stripe.com/' }, 'tiktok')).toBe(false);
    expect(shouldReport({ ...none, tag: 'tiktok' }, 'tiktok')).toBe(false);
  });

  it('reports again when a link names a different source', () => {
    expect(shouldReport({ ...none, tag: 'instagram' }, 'tiktok')).toBe(true);
    expect(shouldReport({ ...none, tag: 'tiktok' }, '')).toBe(true);
  });
});
