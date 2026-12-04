/**
 * The counting behind the deal finder's offer stats page. The API hands over raw
 * timestamps; everything is bucketed here so a "day" is the viewer's day, not UTC's.
 */

export interface OfferRow {
  at: string;
  title: string;
  make: string | null;
  link: string | null;
  asking: number;
  offered: number;
  currency: string;
  median: number | null;
}

export interface OfferStatsData {
  offers: OfferRow[];
  /** One entry per shop guitar, dated when it was listed: a listed guitar is a bought guitar. */
  bought: { at: string; title: string }[];
}

export type Granularity = 'day' | 'week' | 'month' | 'year';

const DAY_MS = 86_400_000;

const startOf: Record<Granularity, (d: Date) => Date> = {
  day: d => new Date(d.getFullYear(), d.getMonth(), d.getDate()),
  // Weeks run Sunday to Saturday
  week: d => new Date(d.getFullYear(), d.getMonth(), d.getDate() - d.getDay()),
  month: d => new Date(d.getFullYear(), d.getMonth(), 1),
  year: d => new Date(d.getFullYear(), 0, 1),
};

// Built from calendar parts, not by adding milliseconds, so daylight saving can't shift a bucket
const next: Record<Granularity, (d: Date) => Date> = {
  day: d => new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1),
  week: d => new Date(d.getFullYear(), d.getMonth(), d.getDate() + 7),
  month: d => new Date(d.getFullYear(), d.getMonth() + 1, 1),
  year: d => new Date(d.getFullYear() + 1, 0, 1),
};

/** How many buckets the chart shows; years show everything there is. */
const CHART_BUCKETS: Record<Exclude<Granularity, 'year'>, number> = { day: 30, week: 26, month: 12 };

/**
 * Drops guitars listed before the day of the first logged offer. Those were bought before
 * offers were being recorded, so counting them next to the offers would flatter the hit rate.
 */
export function clipToOfferLog(data: OfferStatsData): OfferStatsData {
  if (data.offers.length === 0) return { ...data, bought: [] };
  const first = Math.min(...data.offers.map(o => new Date(o.at).getTime()));
  const from = startOf.day(new Date(first)).getTime();
  return { ...data, bought: data.bought.filter(b => new Date(b.at).getTime() >= from) };
}

export interface PeriodCounts {
  today: number;
  week: number;
  month: number;
  year: number;
  total: number;
}

export function periodCounts(times: number[], now: Date): PeriodCounts {
  const since = (g: Granularity) => {
    const from = startOf[g](now).getTime();
    return times.filter(t => t >= from).length;
  };
  return { today: since('day'), week: since('week'), month: since('month'), year: since('year'), total: times.length };
}

export interface SeriesPoint {
  start: number;
  label: string;
  offers: number;
  bought: number;
}

function bucketLabel(start: Date, g: Granularity): string {
  if (g === 'year') return String(start.getFullYear());
  if (g === 'month') return start.toLocaleDateString('en-US', { month: 'short', year: '2-digit' });
  return start.toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
}

export function buildSeries(offerTimes: number[], boughtTimes: number[], g: Granularity, now: Date): SeriesPoint[] {
  let first = startOf[g](now);
  if (g === 'year') {
    const earliest = Math.min(now.getTime(), ...offerTimes, ...boughtTimes);
    first = startOf.year(new Date(earliest));
  } else {
    for (let i = 1; i < CHART_BUCKETS[g]; i++) first = startOf[g](new Date(first.getTime() - 1));
  }

  const points: SeriesPoint[] = [];
  const index = new Map<number, SeriesPoint>();
  for (let d = first; d.getTime() <= now.getTime(); d = next[g](d)) {
    const point = { start: d.getTime(), label: bucketLabel(d, g), offers: 0, bought: 0 };
    points.push(point);
    index.set(point.start, point);
  }
  for (const t of offerTimes) {
    const point = index.get(startOf[g](new Date(t)).getTime());
    if (point) point.offers++;
  }
  for (const t of boughtTimes) {
    const point = index.get(startOf[g](new Date(t)).getTime());
    if (point) point.bought++;
  }
  return points;
}

export interface OfferInsights {
  firstOfferAt: number | null;
  /** Days from the first offer to now, at least 1. */
  spanDays: number;
  perDay: number;
  perWeek: number;
  perMonth: number;
  perYear: number;
  /** Guitars listed since the day of the first logged offer. */
  boughtSinceFirstOffer: number;
  /** Guitars listed per offer sent, 0 to 1; null until there is an offer. */
  hitRate: number | null;
  /** Average of (asking - offered) / asking, 0 to 1. */
  avgOffAsking: number | null;
  /** Average of (median - offered) / median over offers that had a trusted median. */
  avgUnderMedian: number | null;
  totalOffered: number;
  avgOffer: number | null;
  busiestDay: { start: number; count: number } | null;
  /** Days with an offer, counted back from today (or yesterday, if today has none yet). */
  currentStreak: number;
  longestStreak: number;
  activeDays: number;
  byWeekday: number[];
  byHour: number[];
  topMakes: { make: string; count: number }[];
}

export function offerInsights(data: OfferStatsData, now: Date): OfferInsights {
  const offers = data.offers;
  const times = offers.map(o => new Date(o.at).getTime());
  const firstOfferAt = times.length ? Math.min(...times) : null;
  const spanDays = firstOfferAt == null ? 1 : Math.max(1, (now.getTime() - firstOfferAt) / DAY_MS);
  const perDay = offers.length / spanDays;

  const boughtSinceFirstOffer = firstOfferAt == null
    ? 0
    : clipToOfferLog(data).bought.length;

  const avg = (values: number[]) => (values.length ? values.reduce((a, b) => a + b, 0) / values.length : null);

  const perDayCounts = new Map<number, number>();
  const byWeekday = Array<number>(7).fill(0);
  const byHour = Array<number>(24).fill(0);
  const makes = new Map<string, number>();
  for (const [i, t] of times.entries()) {
    const d = new Date(t);
    const day = startOf.day(d).getTime();
    perDayCounts.set(day, (perDayCounts.get(day) ?? 0) + 1);
    byWeekday[d.getDay()]++;
    byHour[d.getHours()]++;
    const make = offers[i].make?.trim();
    if (make) makes.set(make, (makes.get(make) ?? 0) + 1);
  }

  let busiestDay: OfferInsights['busiestDay'] = null;
  for (const [start, count] of perDayCounts) {
    if (!busiestDay || count > busiestDay.count) busiestDay = { start, count };
  }

  const prevDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate() - 1);
  const streakEndingAt = (from: Date) => {
    let n = 0;
    for (let d = from; perDayCounts.has(d.getTime()); d = prevDay(d)) n++;
    return n;
  };
  const today = startOf.day(now);
  const currentStreak = streakEndingAt(today) || streakEndingAt(prevDay(today));
  let longestStreak = 0;
  for (const start of perDayCounts.keys()) {
    // Only count from the last day of a run
    if (!perDayCounts.has(next.day(new Date(start)).getTime())) {
      longestStreak = Math.max(longestStreak, streakEndingAt(new Date(start)));
    }
  }

  return {
    firstOfferAt,
    spanDays,
    perDay,
    perWeek: perDay * 7,
    perMonth: perDay * (365 / 12),
    perYear: perDay * 365,
    boughtSinceFirstOffer,
    hitRate: offers.length ? boughtSinceFirstOffer / offers.length : null,
    avgOffAsking: avg(offers.filter(o => o.asking > 0).map(o => (o.asking - o.offered) / o.asking)),
    avgUnderMedian: avg(offers.filter(o => o.median != null && o.median > 0).map(o => (o.median! - o.offered) / o.median!)),
    totalOffered: offers.reduce((sum, o) => sum + o.offered, 0),
    avgOffer: avg(offers.map(o => o.offered)),
    busiestDay,
    currentStreak,
    longestStreak,
    activeDays: perDayCounts.size,
    byWeekday,
    byHour,
    topMakes: [...makes].map(([make, count]) => ({ make, count })).sort((a, b) => b.count - a.count).slice(0, 6),
  };
}

export interface OfferPlan {
  guitars: number;
  offersPerYear: number;
  offersPerMonth: number;
  offersPerWeek: number;
  offersPerDay: number;
}

/** Offers needed to clear a yearly profit target; null when an input makes it unanswerable. */
export function planOffers(targetProfit: number, profitPerGuitar: number, hitRate: number): OfferPlan | null {
  if (!(targetProfit > 0) || !(profitPerGuitar > 0) || !(hitRate > 0)) return null;
  const guitars = targetProfit / profitPerGuitar;
  const offersPerYear = guitars / hitRate;
  return {
    guitars,
    offersPerYear,
    offersPerMonth: offersPerYear / 12,
    offersPerWeek: offersPerYear / 52,
    offersPerDay: offersPerYear / 365,
  };
}
