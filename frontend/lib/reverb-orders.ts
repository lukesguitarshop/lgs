/** Reverb sales as /admin/reverb-orders returns them, and how they read in the admin. */

export interface ReverbOrderAddress {
  fullName: string;
  line1: string;
  line2: string | null;
  city: string;
  state: string;
  postalCode: string;
  country: string;
  phone: string | null;
}

export interface ReverbOrder {
  orderNumber: string;
  title: string;
  quantity: number;
  status: string;
  createdAt: string;
  buyerName: string;
  price: number | null;
  total: number | null;
  payout: number | null;
  currency: string;
  payoutCurrency: string;
  localPickup: boolean;
  trackingCarrier: string | null;
  trackingNumber: string | null;
  url: string | null;
  transactionId: string | null;
  shippingAddress: ReverbOrderAddress | null;
}

export interface ReverbOrdersPage {
  total: number;
  page: number;
  totalPages: number;
  orders: ReverbOrder[];
}

/** The address as it goes on a label, one part per line. US addresses leave the country off. */
export function addressLines(address: ReverbOrderAddress): string[] {
  const stateZip = [address.state, address.postalCode].filter(Boolean).join(' ');
  return [
    address.fullName,
    address.line1,
    address.line2,
    [address.city, stateZip].filter(Boolean).join(', '),
    address.country === 'US' ? '' : address.country,
  ]
    .map((line) => line?.trim() ?? '')
    .filter(Boolean);
}

export type ReverbStatusTone = 'good' | 'waiting' | 'bad';

const STATUSES: Record<string, [string, ReverbStatusTone]> = {
  unpaid: ['Unpaid', 'waiting'],
  payment_pending: ['Payment pending', 'waiting'],
  pending_review: ['In review, don’t ship', 'waiting'],
  blocked: ['Blocked, don’t ship', 'bad'],
  paid: ['Payment Received', 'good'],
  shipped: ['Shipped', 'good'],
  picked_up: ['Picked up', 'good'],
  received: ['Delivered', 'good'],
  refunded: ['Refunded', 'bad'],
  cancelled: ['Cancelled', 'bad'],
};

export function reverbStatus(status: string): { label: string; tone: ReverbStatusTone } {
  const [label, tone] = STATUSES[status] ?? [status.replace(/_/g, ' '), 'waiting'];
  return { label, tone };
}

/** Cancelled on Reverb but still counted as a sale in Finances, which only the admin can undo. */
export function needsFinanceCheck(order: ReverbOrder): boolean {
  return !!order.transactionId && reverbStatus(order.status).tone === 'bad';
}
