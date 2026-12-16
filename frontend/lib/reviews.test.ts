import { describe, expect, it } from 'vitest';
import { averageRating, isFirstPartyReview, reviewsForListing, type ShopReview } from './reviews';

function review(extra: Partial<ShopReview>): ShopReview {
  return {
    id: 'r',
    guitar_name: 'Gibson SG Standard 1999 - Heritage Cherry',
    reviewer_name: 'Sam T.',
    review_date: '2026-01-01T00:00:00Z',
    rating: 5,
    review_text: 'Great guitar.',
    source: 'reverb',
    ...extra,
  };
}

describe('reviews', () => {
  it('matches a review to its guitar by title, ignoring case and stray spaces', () => {
    const reviews = [
      review({ id: 'a' }),
      review({ id: 'b', guitar_name: ' gibson sg standard 1999 - heritage cherry ' }),
      review({ id: 'c', guitar_name: 'Gibson SG Standard 2013 - Heritage Cherry' }),
      review({ id: 'd', guitar_name: null }),
    ];
    const matched = reviewsForListing(reviews, 'Gibson SG Standard 1999 - Heritage Cherry');
    expect(matched.map((r) => r.id).sort()).toEqual(['a', 'b']);
  });

  it('puts the newest review first', () => {
    const matched = reviewsForListing(
      [review({ id: 'old', review_date: '2024-01-01T00:00:00Z' }), review({ id: 'new' })],
      'Gibson SG Standard 1999 - Heritage Cherry',
    );
    expect(matched.map((r) => r.id)).toEqual(['new', 'old']);
  });

  it('treats only reviews written on the site as first-party', () => {
    expect(isFirstPartyReview(review({ source: 'site' }))).toBe(true);
    expect(isFirstPartyReview(review({ source: 'reverb' }))).toBe(false);
    expect(isFirstPartyReview(review({ source: undefined }))).toBe(false);
  });

  it('averages ratings to one decimal', () => {
    expect(averageRating([])).toBeNull();
    expect(averageRating([review({ rating: 5 }), review({ rating: 4 }), review({ rating: 4 })])).toBe(4.3);
  });
});
