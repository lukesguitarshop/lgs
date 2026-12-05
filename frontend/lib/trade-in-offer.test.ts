import { describe, expect, it } from 'vitest';
import { suggestTradeIn, tradeInProfit } from './trade-in-offer';

describe('tradeInProfit', () => {
  it('takes 9.1% + $30 off the resale and the label off the buy, with no sales tax', () => {
    // sell: 2000 * 0.909 - 30 = 1788; buy: 1400 + 30 label
    expect(tradeInProfit(1400, { resale: 2000 })).toBeCloseTo(358, 5);
    expect(tradeInProfit(1400, { resale: 2000, labelCost: 60 })).toBeCloseTo(328, 5);
  });
});

describe('suggestTradeIn', () => {
  it('suggests cash that leaves $250 and at most $200, rounded down to $5', () => {
    // room 1788 - 30 = 1758; 1758 - 250 = 1508 -> 1505; 1758 - 200 = 1558 -> 1555
    const s = suggestTradeIn({ resale: 2000 });
    expect(s).toMatchObject({ kind: 'offer', cash: 1505, maxCash: 1555 });
    expect(tradeInProfit(s!.cash, { resale: 2000 })).toBeGreaterThanOrEqual(250);
    expect(tradeInProfit(s!.maxCash, { resale: 2000 })).toBeGreaterThanOrEqual(200);
  });

  it('adds the credit bonus on top of cash, rounded down to $5', () => {
    // 1505 * 1.10 = 1655.5 -> 1655; 1555 * 1.10 = 1710.5 -> 1710
    expect(suggestTradeIn({ resale: 2000 })).toMatchObject({ credit: 1655, maxCredit: 1710 });
    // 1505 * 1.15 = 1730.75 -> 1730
    expect(suggestTradeIn({ resale: 2000, creditBonusPercent: 15 })?.credit).toBe(1730);
    expect(suggestTradeIn({ resale: 2000, creditBonusPercent: 0 })).toMatchObject({ cash: 1505, credit: 1505 });
  });

  it('takes a dearer label off the offer', () => {
    // room 1788 - 80 = 1708; 1708 - 250 = 1458 -> 1455
    expect(suggestTradeIn({ resale: 2000, labelCost: 80 })?.cash).toBe(1455);
  });

  it('reports no room when a guitar is too cheap to clear $250', () => {
    // 300 * 0.909 - 30 - 30 = 212.7
    expect(suggestTradeIn({ resale: 300 })).toMatchObject({ kind: 'none', cash: 0, credit: 0 });
  });

  it('returns nothing without a usable resale price or with bad inputs', () => {
    expect(suggestTradeIn({ resale: 0 })).toBeNull();
    expect(suggestTradeIn({ resale: NaN })).toBeNull();
    expect(suggestTradeIn({ resale: 2000, labelCost: NaN })).toBeNull();
    expect(suggestTradeIn({ resale: 2000, creditBonusPercent: -5 })).toBeNull();
  });
});
