export interface Transaction {
  id: string;
  date: string;
  guitarName: string;
  listingId: string | null;
  purchasePrice: number | null;
  transactionType: 'sold' | 'traded' | 'for_sale';
  soldVia: string | null;
  tradeFor: string[] | null;
  revenue: number | null;
  shippingCost: number | null;
  profit: number | null;
  trackingCarrier: string | null;
  trackingNumber: string | null;
  // Records only: none of these feed revenue, profit or any total.
  purchaseDate: string | null;
  purchaseSource: string | null;
  purchaseReference: string | null;
  costNotes: string | null;
  salePrice: number | null;
  saleFees: number | null;
  salesTaxCollected: number | null;
  buyerState: string | null;
  receiptCount?: number;
  needsReview: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface CreateTransactionRequest {
  date: string;
  guitarName: string;
  purchasePrice: number | null;
  transactionType: 'sold' | 'traded' | 'for_sale';
  soldVia: string | null;
  tradeFor: string[] | null;
  revenue: number | null;
  shippingCost: number | null;
  profit: number | null;
  trackingCarrier: string | null;
  trackingNumber: string | null;
  purchaseDate?: string | null;
  purchaseSource?: string | null;
  purchaseReference?: string | null;
  costNotes?: string | null;
  salePrice?: number | null;
  saleFees?: number | null;
  salesTaxCollected?: number | null;
  buyerState?: string | null;
}
