import { describe, expect, it } from 'vitest';
import { buildSeries, clipToOfferLog, offerInsights, periodCounts, planOffers, type OfferRow } from './offer-stats';

// Wednesday 2 Dec 2026, mid-afternoon local time
const now = new Date(2026, 11, 2, 15, 0);
const at = (y: number, m: number, d: number, h = 12) => new Date(y, m - 1, d, h).toISOString();
const offer = (when: string, asking = 1000, offered = 800, median: number | null = 1000, make = 'Gibson'): OfferRow =>
  ({ at: when, title: 'Guitar', make, link: null, asking, offered, currency: 'USD', median });

describe('periodCounts', () => {
  it('counts today, this week (from Sunday), this month, this year and everything', () => {
    const times = [
      at(2026, 12, 2, 9),  // today
      at(2026, 12, 1),     // this week, this month
      at(2026, 11, 29),    // Sunday: this week, last month
      at(2026, 11, 28),    // last week
      at(2026, 3, 1),      // this year
      at(2025, 6, 1),      // last year
    ].map(t => new Date(t).getTime());
    expect(periodCounts(times, now)).toEqual({ today: 1, week: 3, month: 2, year: 5, total: 6 });
  });
});

describe('buildSeries', () => {
  it('fills 30 daily buckets ending today, zeros included', () => {
    const offers = [at(2026, 12, 2), at(2026, 12, 2, 8), at(2026, 11, 30)].map(t => new Date(t).getTime());
    const bought = [new Date(at(2026, 12, 1)).getTime()];
    const series = buildSeries(offers, bought, 'day', now);
    expect(series).toHaveLength(30);
    expect(series.at(-1)).toMatchObject({ offers: 2, bought: 0 });
    expect(series.at(-2)).toMatchObject({ offers: 0, bought: 1 });
    expect(series.at(-3)).toMatchObject({ offers: 1, bought: 0 });
  });

  it('covers every year back to the earliest record', () => {
    const series = buildSeries([new Date(at(2026, 5, 1)).getTime()], [new Date(at(2024, 5, 1)).getTime()], 'year', now);
    expect(series.map(p => [p.label, p.offers, p.bought])).toEqual([['2024', 0, 1], ['2025', 0, 0], ['2026', 1, 0]]);
  });
});

describe('offerInsights', () => {
  it('measures hit rate against guitars listed since the first offer', () => {
    const insights = offerInsights({
      offers: [offer(at(2026, 11, 22)), offer(at(2026, 11, 30)), offer(at(2026, 12, 1)), offer(at(2026, 12, 2), 1000, 900, null, 'Fender')],
      bought: [{ at: at(2026, 10, 1), title: 'Before the log' }, { at: at(2026, 11, 25), title: 'After' }],
    }, now);
    expect(insights.boughtSinceFirstOffer).toBe(1);
    expect(insights.hitRate).toBe(0.25);
    expect(insights.avgOffAsking).toBeCloseTo(0.175);
    expect(insights.avgUnderMedian).toBeCloseTo(0.2);
    expect(insights.totalOffered).toBe(3300);
    expect(insights.currentStreak).toBe(3);
    expect(insights.longestStreak).toBe(3);
    expect(insights.activeDays).toBe(4);
    expect(insights.topMakes[0]).toEqual({ make: 'Gibson', count: 3 });
  });

  it('keeps yesterday\'s streak alive until today has an offer', () => {
    const insights = offerInsights({ offers: [offer(at(2026, 11, 30)), offer(at(2026, 12, 1))], bought: [] }, now);
    expect(insights.currentStreak).toBe(2);
  });

  it('has no hit rate without offers', () => {
    expect(offerInsights({ offers: [], bought: [{ at: at(2026, 1, 1), title: 'x' }] }, now).hitRate).toBeNull();
  });
});

describe('clipToOfferLog', () => {
  it('drops guitars listed before the day of the first offer', () => {
    const clipped = clipToOfferLog({
      offers: [offer(at(2026, 12, 2, 14))],
      bought: [{ at: at(2026, 12, 1), title: 'Day before' }, { at: at(2026, 12, 2, 9), title: 'Same morning' }, { at: at(2026, 12, 3), title: 'After' }],
    });
    expect(clipped.bought.map(b => b.title)).toEqual(['Same morning', 'After']);
  });

  it('counts no guitars until there is an offer', () => {
    expect(clipToOfferLog({ offers: [], bought: [{ at: at(2026, 12, 1), title: 'x' }] }).bought).toEqual([]);
  });
});

describe('planOffers', () => {
  it('works back from a profit target to offers', () => {
    // $50,000 at $500 a guitar is 100 guitars; at a 5% hit rate that is 2,000 offers
    const plan = planOffers(50000, 500, 0.05)!;
    expect(plan.guitars).toBe(100);
    expect(plan.offersPerYear).toBeCloseTo(2000);
    expect(plan.offersPerWeek).toBeCloseTo(2000 / 52);
  });

  it('is unanswerable with a zero input', () => {
    expect(planOffers(50000, 0, 0.05)).toBeNull();
    expect(planOffers(50000, 500, 0)).toBeNull();
    expect(planOffers(NaN, 500, 0.05)).toBeNull();
  });
});
