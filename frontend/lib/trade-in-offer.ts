// Suggested trade-in offers: what to pay in cash or store credit so reselling the guitar at
// its sold median leaves the same $200-250 profit the deal finder's offers aim for.

import { MIN_PROFIT, SELL_FEE_RATE, SELL_SHIPPING, TARGET_PROFIT } from './offer';

/** Prepaid label the shop sends the customer; the same rate as shipping a sold guitar out. */
export const DEFAULT_LABEL_COST = SELL_SHIPPING;
/** How much more the store credit offer is than the cash offer, in percent. */
export const DEFAULT_CREDIT_BONUS_PERCENT = 10;

export interface TradeInInput {
  /** Expected resale price: the sold median unless overridden. */
  resale: number;
  /** Cost of the prepaid label that brings the guitar in. */
  labelCost?: number;
  /** Store credit premium over cash, in percent. */
  creditBonusPercent?: number;
}

export interface TradeInSuggestion {
  /** offer: there is a price worth offering; none: no cash offer leaves TARGET_PROFIT. */
  kind: 'offer' | 'none';
  /** Opening cash offer, leaving at least TARGET_PROFIT. */
  cash: number;
  /** Most cash to pay, leaving at least MIN_PROFIT. */
  maxCash: number;
  /** Opening store credit offer: cash plus the credit bonus. */
  credit: number;
  /** Most store credit to give: max cash plus the credit bonus. */
  maxCredit: number;
}

const floor5 = (n: number) => Math.floor(n / 5) * 5;

/** What reselling at `resale` brings in after Reverb fees and outbound shipping. */
const saleNet = (resale: number) => resale * (1 - SELL_FEE_RATE) - SELL_SHIPPING;

/**
 * Profit from paying `paid` for a trade-in and reselling it. No sales tax on the buy side -
 * a trade-in is bought from the customer, not a shop - but the prepaid label is ours.
 */
export function tradeInProfit(paid: number, { resale, labelCost = DEFAULT_LABEL_COST }: TradeInInput): number {
  return saleNet(resale) - labelCost - paid;
}

export function suggestTradeIn(input: TradeInInput): TradeInSuggestion | null {
  const { resale, labelCost = DEFAULT_LABEL_COST, creditBonusPercent = DEFAULT_CREDIT_BONUS_PERCENT } = input;
  if (!(resale > 0) || !(labelCost >= 0) || !(creditBonusPercent >= 0)) return null;

  const room = saleNet(resale) - labelCost;
  const cash = floor5(room - TARGET_PROFIT);
  const maxCash = floor5(room - MIN_PROFIT);
  const withBonus = (n: number) => floor5(n * (1 + creditBonusPercent / 100));

  if (cash <= 0) return { kind: 'none', cash: 0, maxCash: 0, credit: 0, maxCredit: 0 };
  return { kind: 'offer', cash, maxCash, credit: withBonus(cash), maxCredit: withBonus(maxCash) };
}
