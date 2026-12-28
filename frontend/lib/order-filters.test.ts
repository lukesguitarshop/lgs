import { describe, expect, it } from 'vitest';
import { filterOrders, NO_ORDER_FILTERS, orderChannel, type FilterableOrder } from './order-filters';

const order = (over: Partial<FilterableOrder> = {}): FilterableOrder => ({
  paymentMethod: 'stripe',
  status: 'completed',
  ...over,
});

describe('orderChannel', () => {
  it('reads each channel, and an order with no source as website', () => {
    expect(orderChannel(order())).toBe('website');
    expect(orderChannel(order({ source: 'web', orderType: 'deposit' }))).toBe('website');
    expect(orderChannel(order({ source: 'in_person' }))).toBe('in_person');
    expect(orderChannel(order({ source: 'web', orderType: 'merch' }))).toBe('merch');
    expect(orderChannel(order({ source: 'ebay', paymentMethod: 'ebay' }))).toBe('ebay');
  });
});

describe('filterOrders', () => {
  it('keeps everything, in order, with no filters', () => {
    const orders = [order(), order({ status: 'cancelled' }), order({ source: 'ebay' })];
    expect(filterOrders(orders, NO_ORDER_FILTERS)).toEqual(orders);
  });

  it('lists only what the shop still has to pack under To ship', () => {
    const website = order();
    const ebay = order({ source: 'ebay' });
    const orders = [
      website,
      ebay,
      order({ orderType: 'merch' }),
      order({ orderType: 'deposit' }),
      order({ source: 'in_person', fulfillment: 'handed_over' }),
      order({ status: 'pending' }),
      order({ status: 'shipped' }),
      order({ status: 'cancelled' }),
    ];
    expect(filterOrders(orders, { channel: 'all', status: 'to_ship' })).toEqual([website, ebay]);
  });

  it('puts held orders and missing buyer details under Needs attention', () => {
    const held = order({ status: 'pending' });
    const nameless = order({ status: 'delivered', needsDetails: true });
    const orders = [held, nameless, order(), order({ status: 'cancelled', needsDetails: true })];
    expect(filterOrders(orders, { channel: 'all', status: 'needs_attention' })).toEqual([held, nameless]);
  });

  it('applies channel and status together', () => {
    const match = order({ source: 'ebay', status: 'shipped' });
    const orders = [match, order({ source: 'ebay' }), order({ status: 'shipped' })];
    expect(filterOrders(orders, { channel: 'ebay', status: 'shipped' })).toEqual([match]);
  });
});
