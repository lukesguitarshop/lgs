/** A guitar in Reverb's catalog, as the lookup tool's search lists it. */
export interface GuitarLookupResult {
  productId: string;
  title: string;
  imageUrl?: string | null;
  /** Cheapest used one for sale on Reverb now. */
  usedLowPrice?: number | null;
}

export interface SavedGuitarPrices {
  /** Everything paid to get it, tax and shipping included. */
  boughtFor?: number | null;
  listAt?: number | null;
}

export interface SavedGuitar extends SavedGuitarPrices {
  id: string;
  productId: string;
  title: string;
  imageUrl?: string | null;
  /** The sold median as last fetched from Reverb. */
  soldMedian?: number | null;
  createdAt: string;
}
