import { isHandedOver, isInPersonOrder, type OrderProvenance } from './orders';

/**
 * The quick filters above the admin Orders tab. Every sale lives in one list whatever
 * channel it came through, so these are what tell the channels apart.
 */
export type OrderChannel = 'website' | 'in_person' | 'merch' | 'ebay';

export type OrderStatusFilter =
  | 'to_ship'
  | 'needs_attention'
  | 'shipped'
  | 'delivered'
  | 'cancelled';

export interface OrderFilterState {
  channel: OrderChannel | 'all';
  status: OrderStatusFilter | 'all';
}

export const NO_ORDER_FILTERS: OrderFilterState = { channel: 'all', status: 'all' };

export const ORDER_CHANNELS: { value: OrderFilterState['channel']; label: string }[] = [
  { value: 'all', label: 'All' },
  { value: 'website', label: 'Website' },
  { value: 'in_person', label: 'In person' },
  { value: 'merch', label: 'Merch' },
  { value: 'ebay', label: 'eBay' },
];

export const ORDER_STATUSES: { value: OrderFilterState['status']; label: string }[] = [
  { value: 'all', label: 'Any status' },
  { value: 'to_ship', label: 'To ship' },
  { value: 'needs_attention', label: 'Needs attention' },
  { value: 'shipped', label: 'Shipped' },
  { value: 'delivered', label: 'Delivered' },
  { value: 'cancelled', label: 'Cancelled' },
];

export interface FilterableOrder extends OrderProvenance {
  status: string;
  orderType?: string | null;
  needsDetails?: boolean;
}

export function orderChannel(order: FilterableOrder): OrderChannel {
  if (order.source === 'ebay') return 'ebay';
  if (order.orderType === 'merch') return 'merch';
  return isInPersonOrder(order) ? 'in_person' : 'website';
}

function matchesStatus(order: FilterableOrder, filter: OrderFilterState['status']): boolean {
  const status = order.status.toLowerCase();
  switch (filter) {
    case 'all':
      return true;
    case 'to_ship':
      // Only what the shop itself has to pack: Printful ships merch, a deposit is a
      // part payment with nothing to send yet, and a handed-over guitar has already gone.
      return (
        (status === 'completed' || status === 'paid') &&
        order.orderType !== 'merch' &&
        order.orderType !== 'deposit' &&
        !isHandedOver(order)
      );
    case 'needs_attention':
      // "pending" is an order parked for review, so it must not be shipped yet.
      return status === 'pending' || (!!order.needsDetails && status !== 'cancelled');
    default:
      return status === filter;
  }
}

export function filterOrders<T extends FilterableOrder>(orders: T[], filters: OrderFilterState): T[] {
  return orders.filter(
    (order) =>
      (filters.channel === 'all' || orderChannel(order) === filters.channel) &&
      matchesStatus(order, filters.status)
  );
}
