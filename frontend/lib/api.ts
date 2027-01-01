// API client utility for communicating with the .NET backend

import { getToken } from './auth';

export const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL || 'http://localhost:5000/api';

/**
 * Thrown for every failed API call. It is a real Error so callers' usual
 * `err instanceof Error ? err.message : fallback` shows the server's message
 * (e.g. "Email already registered") instead of the generic fallback.
 */
export class ApiError extends Error {
  status?: number;

  constructor(message: string, status?: number) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

/**
 * Get auth headers if token exists
 */
function getAuthHeaders(): Record<string, string> {
  const token = getToken();
  if (!token) return {};
  return { Authorization: `Bearer ${token}` };
}

/**
 * Generic fetch wrapper with error handling
 */
async function fetchApi<T>(
  endpoint: string,
  options?: RequestInit
): Promise<T> {
  const url = `${API_BASE_URL}${endpoint}`;

  try {
    const response = await fetch(url, {
      ...options,
      headers: {
        'Content-Type': 'application/json',
        ...options?.headers,
      },
    });

    if (!response.ok) {
      // Try to get error message from response body
      let errorMessage = `API request failed: ${response.statusText}`;
      try {
        const errorBody = await response.json();
        if (errorBody.errors) {
          // ASP.NET validation errors
          errorMessage = `Validation errors: ${JSON.stringify(errorBody.errors)}`;
        } else if (errorBody.error) {
          errorMessage = errorBody.error;
        } else if (errorBody.message) {
          errorMessage = errorBody.message;
        } else if (errorBody.title) {
          errorMessage = errorBody.title;
        }
      } catch {
        // Response body is not JSON, use default message
      }
      throw new ApiError(errorMessage, response.status);
    }

    // 204 carries no body; calling .json() on it throws. Endpoints use it to mean
    // "nothing here" (no featured listing, no review written yet), which is a normal
    // answer rather than an error.
    if (response.status === 204) {
      return null as T;
    }

    return response.json();
  } catch (error) {
    if (error instanceof ApiError) throw error;
    // fetch() itself rejects with a TypeError when the request never got an
    // answer (offline, server down, blocked by CORS). Its own text ("Failed to
    // fetch", "Load failed") means nothing to a shopper.
    if (error instanceof TypeError) {
      throw new ApiError("Couldn't reach the server. Check your connection and try again.");
    }
    throw new ApiError(error instanceof Error ? error.message : String(error));
  }
}

/**
 * API client methods
 */
export const api = {
  // GET request
  get: <T>(endpoint: string, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, { ...options, method: 'GET' });
  },

  // POST request
  post: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'POST',
      body: data ? JSON.stringify(data) : undefined,
    });
  },

  // PUT request
  put: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'PUT',
      body: data ? JSON.stringify(data) : undefined,
    });
  },

  // DELETE request
  delete: <T>(endpoint: string, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, { ...options, method: 'DELETE' });
  },

  // PATCH request
  patch: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'PATCH',
      body: data ? JSON.stringify(data) : undefined,
    });
  },

  // Authenticated GET request (includes JWT token if available)
  authGet: <T>(endpoint: string, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'GET',
      headers: { ...getAuthHeaders(), ...options?.headers },
    });
  },

  // Authenticated POST request (includes JWT token if available)
  authPost: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'POST',
      body: data ? JSON.stringify(data) : undefined,
      headers: { ...getAuthHeaders(), ...options?.headers },
    });
  },

  // Authenticated PUT request (includes JWT token if available)
  authPut: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'PUT',
      body: data ? JSON.stringify(data) : undefined,
      headers: { ...getAuthHeaders(), ...options?.headers },
    });
  },

  // Authenticated PATCH request (includes JWT token if available)
  authPatch: <T>(endpoint: string, data?: unknown, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'PATCH',
      body: data ? JSON.stringify(data) : undefined,
      headers: { ...getAuthHeaders(), ...options?.headers },
    });
  },

  // Authenticated DELETE request (includes JWT token if available)
  authDelete: <T>(endpoint: string, options?: RequestInit): Promise<T> => {
    return fetchApi<T>(endpoint, {
      ...options,
      method: 'DELETE',
      headers: { ...getAuthHeaders(), ...options?.headers },
    });
  },
};

// Deal Finder API
import type { PotentialBuy, PotentialBuyStats, PaginatedPotentialBuys } from './types/potential-buy';
import type { ProductPriceResponse, ReverbListingPreview } from './types/product-price';
import type { GuitarLookupResult, SavedGuitar, SavedGuitarPrices } from './types/guitar-lookup';

export async function getPotentialBuys(
  status?: string,
  sort?: string,
  page = 1,
  perPage = 20,
  search?: string,
  minPrice?: number,
  maxPrice?: number,
  maxSellerReviews?: number,
  atOrBelowMedian = false
): Promise<PaginatedPotentialBuys> {
  const params = new URLSearchParams();
  if (status) params.set('status', status);
  if (sort) params.set('sort', sort);
  params.set('page', String(page));
  params.set('perPage', String(perPage));
  if (search) params.set('search', search);
  if (minPrice != null) params.set('minPrice', String(minPrice));
  if (maxPrice != null) params.set('maxPrice', String(maxPrice));
  if (maxSellerReviews != null) params.set('maxSellerReviews', String(maxSellerReviews));
  if (atOrBelowMedian) params.set('atOrBelowMedian', 'true');

  return api.authGet<PaginatedPotentialBuys>(`/admin/potential-buys?${params}`);
}

export async function getPotentialBuyStats(): Promise<PotentialBuyStats> {
  return api.authGet<PotentialBuyStats>('/admin/potential-buys/stats');
}

export async function dismissPotentialBuy(id: string): Promise<{ message: string }> {
  return api.authPatch<{ message: string }>(`/admin/potential-buys/${id}/dismiss`);
}

export async function dismissPotentialBuysBulk(ids: string[]): Promise<{ message: string; dismissed: number }> {
  return api.authPost<{ message: string; dismissed: number }>('/admin/potential-buys/dismiss-bulk', { ids });
}

export async function dismissAllPotentialBuys(status?: 'deals' | 'no-price-guide'): Promise<{ message: string; dismissed: number }> {
  const query = status === 'no-price-guide' ? '?status=no-price-guide' : '';
  return api.authPost<{ message: string; dismissed: number }>(`/admin/potential-buys/dismiss-all${query}`);
}

export async function markPotentialBuyPurchased(id: string): Promise<{ message: string }> {
  return api.authPatch<{ message: string }>(`/admin/potential-buys/${id}/purchased`);
}

export async function deletePotentialBuy(id: string): Promise<{ message: string }> {
  return api.authDelete<{ message: string }>(`/admin/potential-buys/${id}`);
}

/** A Reverb product's cached sold history, for the deal finders' sold-history panel. */
export async function getProductPrice(productId: string): Promise<ProductPriceResponse> {
  return api.authGet<ProductPriceResponse>(`/admin/product-prices/${productId}`);
}

/** Guitars in Reverb's catalog matching what was typed into the lookup tool. */
export async function searchGuitars(query: string): Promise<GuitarLookupResult[]> {
  return api.authGet<GuitarLookupResult[]>(`/admin/guitar-lookup/search?q=${encodeURIComponent(query)}`);
}

/** The sold price of one product picked in the lookup tool. */
export async function getGuitarLookupPrice(productId: string): Promise<TradeInSoldPrice> {
  return api.authGet<TradeInSoldPrice>(`/admin/guitar-lookup/products/${productId}`);
}

export async function getSavedGuitars(): Promise<SavedGuitar[]> {
  return api.authGet<SavedGuitar[]>('/admin/guitar-lookup/saved');
}

export async function saveGuitar(guitar: { productId: string; imageUrl?: string | null } & SavedGuitarPrices): Promise<SavedGuitar> {
  return api.authPost<SavedGuitar>('/admin/guitar-lookup/saved', guitar);
}

export async function updateSavedGuitar(id: string, prices: SavedGuitarPrices): Promise<SavedGuitar> {
  return api.authPut<SavedGuitar>(`/admin/guitar-lookup/saved/${id}`, prices);
}

export async function deleteSavedGuitar(id: string): Promise<void> {
  await api.authDelete(`/admin/guitar-lookup/saved/${id}`);
}

/** A Reverb listing's photos and details, sold ones included (reverb.com hides those). */
export async function getReverbListing(listingId: string): Promise<ReverbListingPreview> {
  return api.authGet<ReverbListingPreview>(`/admin/reverb-listings/${listingId}`);
}

/** A pasted reverb.com/p/... link, or the listing's current product ID to confirm it as right. */
export type ProductTarget = { url: string } | { productId: string };

/** Tie a Reverb deal-finder listing (and future ones with the same make + model) to a Reverb product. */
export async function setPotentialBuyProduct(id: string, target: ProductTarget): Promise<PotentialBuy> {
  return api.authPost<PotentialBuy>(`/admin/potential-buys/${id}/product`, target);
}

/** Send a real offer on a Reverb listing from the shop's Reverb account. */
export async function sendPotentialBuyOffer(id: string, price: number): Promise<{ offeredPrice: number; offeredAt: string }> {
  return api.authPost<{ offeredPrice: number; offeredAt: string }>(`/admin/potential-buys/${id}/offer`, { price });
}

export async function getDealOfferStats(): Promise<import('./offer-stats').OfferStatsData> {
  return api.authGet<import('./offer-stats').OfferStatsData>('/admin/potential-buys/offer-stats');
}

export async function deleteAllPotentialBuys(): Promise<{ success: boolean; message: string; deleted: number }> {
  return api.authPost<{ success: boolean; message: string; deleted: number }>('/admin/potential-buys/cleanup?deleteAll=true');
}

// Deal Finder Scraper
export interface DealFinderResult {
  success: boolean;
  message: string;
  listingsChecked?: number;
  dealsFound?: number;
  withPriceData?: number;
  lookupErrors?: number;
  duration?: string;
  error?: string;
}

export interface DealFinderStatus {
  isRunning: boolean;
  lastQuickCheckAt?: string | null;
}

export interface DealFinderQuickCheckResult {
  ran: boolean;
  message?: string;
  newListings?: number;
  dealsFound?: number;
  lastQuickCheckAt?: string | null;
}

export async function runDealFinder(): Promise<DealFinderResult> {
  return api.authPost<DealFinderResult>('/admin/run-deal-finder');
}

export async function getDealFinderStatus(): Promise<DealFinderStatus> {
  return api.authGet<DealFinderStatus>('/admin/deal-finder/status');
}

// Checks Reverb for listings published since the last check. The server skips it if
// one ran in the last few minutes, so it is safe to call every time the page opens.
export async function quickCheckDealFinder(): Promise<DealFinderQuickCheckResult> {
  return api.authPost<DealFinderQuickCheckResult>('/admin/deal-finder/quick-check');
}

// Sweetwater Deal Finder API
import type { SweetwaterPotentialBuy, SweetwaterPotentialBuyStats, PaginatedSweetwaterPotentialBuys } from './types/sweetwater-potential-buy';

export async function getSweetwaterPotentialBuys(
  status?: string,
  sort?: string,
  page = 1,
  perPage = 20,
  search?: string,
  minPrice?: number,
  maxPrice?: number,
  maxSellerListings?: number,
  atOrBelowMedian = false
): Promise<PaginatedSweetwaterPotentialBuys> {
  const params = new URLSearchParams();
  if (status) params.set('status', status);
  if (sort) params.set('sort', sort);
  params.set('page', String(page));
  params.set('perPage', String(perPage));
  if (search) params.set('search', search);
  if (minPrice != null) params.set('minPrice', String(minPrice));
  if (maxPrice != null) params.set('maxPrice', String(maxPrice));
  if (maxSellerListings != null) params.set('maxSellerListings', String(maxSellerListings));
  if (atOrBelowMedian) params.set('atOrBelowMedian', 'true');

  return api.authGet<PaginatedSweetwaterPotentialBuys>(`/admin/sweetwater-potential-buys?${params}`);
}

export async function getSweetwaterPotentialBuyStats(): Promise<SweetwaterPotentialBuyStats> {
  return api.authGet<SweetwaterPotentialBuyStats>('/admin/sweetwater-potential-buys/stats');
}

export async function dismissSweetwaterPotentialBuy(id: string): Promise<{ message: string }> {
  return api.authPatch<{ message: string }>(`/admin/sweetwater-potential-buys/${id}/dismiss`);
}

export async function dismissSweetwaterPotentialBuysBulk(ids: string[]): Promise<{ message: string; dismissed: number }> {
  return api.authPost<{ message: string; dismissed: number }>('/admin/sweetwater-potential-buys/dismiss-bulk', { ids });
}

export async function dismissAllSweetwaterPotentialBuys(status?: 'deals' | 'no-price-guide'): Promise<{ message: string; dismissed: number }> {
  const query = status === 'no-price-guide' ? '?status=no-price-guide' : '';
  return api.authPost<{ message: string; dismissed: number }>(`/admin/sweetwater-potential-buys/dismiss-all${query}`);
}

export async function markSweetwaterPotentialBuyPurchased(id: string): Promise<{ message: string }> {
  return api.authPatch<{ message: string }>(`/admin/sweetwater-potential-buys/${id}/purchased`);
}

export async function setSweetwaterPotentialBuyProduct(id: string, target: ProductTarget): Promise<SweetwaterPotentialBuy> {
  return api.authPost<SweetwaterPotentialBuy>(`/admin/sweetwater-potential-buys/${id}/product`, target);
}

export async function deleteAllSweetwaterPotentialBuys(): Promise<{ success: boolean; message: string; deleted: number }> {
  return api.authPost<{ success: boolean; message: string; deleted: number }>('/admin/sweetwater-potential-buys/cleanup?deleteAll=true');
}

export async function runSweetwaterDealFinder(): Promise<DealFinderResult> {
  return api.authPost<DealFinderResult>('/admin/run-sweetwater-deal-finder');
}

export async function getSweetwaterDealFinderStatus(): Promise<DealFinderStatus> {
  return api.authGet<DealFinderStatus>('/admin/sweetwater-deal-finder/status');
}

// User Management API
import type { AdminUser, CreateUserRequest, PaginatedUsers, UpdateUserRequest } from './types/admin-user';

export async function createAdminUser(data: CreateUserRequest): Promise<AdminUser> {
  return api.authPost<AdminUser>('/admin/users', data);
}

export async function getAdminUsers(
  search?: string,
  isAdmin?: boolean,
  isGuest?: boolean,
  emailVerified?: boolean,
  page = 1,
  perPage = 20
): Promise<PaginatedUsers> {
  const params = new URLSearchParams();
  if (search) params.set('search', search);
  if (isAdmin !== undefined) params.set('isAdmin', String(isAdmin));
  if (isGuest !== undefined) params.set('isGuest', String(isGuest));
  if (emailVerified !== undefined) params.set('emailVerified', String(emailVerified));
  params.set('page', String(page));
  params.set('perPage', String(perPage));

  return api.authGet<PaginatedUsers>(`/admin/users?${params}`);
}

export async function updateAdminUser(
  id: string,
  data: UpdateUserRequest
): Promise<AdminUser> {
  return api.authPut<AdminUser>(`/admin/users/${id}`, data);
}

export async function deleteAdminUser(
  id: string
): Promise<{ success: boolean; message: string }> {
  return api.authDelete<{ success: boolean; message: string }>(`/admin/users/${id}`);
}

export interface ImpersonateResponse {
  token: string;
  expiresAt: string;
  user: import('./auth').User;
}

/**
 * Get a short-lived token that authenticates as the given customer
 */
export async function impersonateUser(id: string): Promise<ImpersonateResponse> {
  return api.authPost<ImpersonateResponse>(`/admin/users/${id}/impersonate`);
}

// Manual listings
export interface CreatedAdminListing {
  id: string;
  listing_title: string;
  description: string | null;
  condition: string;
  images: string[];
  price: number;
  currency: string;
  disabled: boolean;
  featured: boolean;
  view_count: number;
  watcher_count: number;
  is_reserved: boolean;
}

/** Creates a listing by hand (one that isn't on Reverb). Photos ride along as multipart. */
export async function createAdminListing(formData: FormData): Promise<CreatedAdminListing> {
  const token = getToken();
  const headers: Record<string, string> = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}/admin/listings`, {
      method: 'POST',
      body: formData,
      headers,
    });
  } catch {
    throw new ApiError("Couldn't reach the server. Nothing was created, so check your connection and try again.");
  }
  if (!response.ok) {
    const errBody = await response.json().catch(() => ({}));
    const fallback = response.status === 413
      ? 'Those photos are too large to upload. Remove a few and try again.'
      : 'The listing was not created. Please try again.';
    throw new ApiError(errBody.error || fallback, response.status);
  }
  return response.json();
}

// Trade-in API
import type { TradeInRequestDto, TradeInAddress, AdminTradeInListItem, AdminTradeInDetail, TradeInSoldPrice } from './types/trade-in';
import type { StoreCreditDto } from './types/store-credit';

export async function submitTradeIn(formData: FormData): Promise<{ id: string }> {
  const token = getToken();
  const headers: Record<string, string> = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}/trade-ins`, {
      method: 'POST',
      body: formData,
      headers,
    });
  } catch {
    throw new ApiError("Couldn't reach the shop. Check your connection and try again.");
  }
  if (!response.ok) {
    const errBody = await response.json().catch(() => ({}));
    const fallback = response.status === 413
      ? 'Those photos are too large to upload. Remove a few and try again.'
      : 'Submit failed. Nothing was sent, so please try again.';
    throw new ApiError(errBody.error || fallback, response.status);
  }
  return response.json();
}

export async function getMyTradeIns(): Promise<TradeInRequestDto[]> {
  return api.authGet<TradeInRequestDto[]>('/trade-ins/me');
}

export async function getTradeIn(id: string): Promise<TradeInRequestDto> {
  return api.authGet<TradeInRequestDto>(`/trade-ins/${id}`);
}

export async function acceptTradeInOffer(id: string, type: 'cash' | 'credit', paypalEmail?: string): Promise<TradeInRequestDto> {
  return api.authPost<TradeInRequestDto>(`/trade-ins/${id}/accept`, { type, paypalEmail });
}

export async function setTradeInReturnAddress(id: string, address: TradeInAddress): Promise<TradeInRequestDto> {
  return api.authPost<TradeInRequestDto>(`/trade-ins/${id}/return-address`, address);
}

export async function cancelTradeIn(id: string): Promise<TradeInRequestDto> {
  return api.authPost<TradeInRequestDto>(`/trade-ins/${id}/cancel`);
}

export async function declineTradeInOffer(id: string): Promise<TradeInRequestDto> {
  return api.authPost<TradeInRequestDto>(`/trade-ins/${id}/decline`);
}

// Admin trade-in API
export async function getAdminTradeIns(status?: string): Promise<AdminTradeInListItem[]> {
  const qs = status ? `?status=${encodeURIComponent(status)}` : '';
  return api.authGet<AdminTradeInListItem[]>(`/admin/trade-ins${qs}`);
}

export async function getAdminTradeIn(id: string): Promise<AdminTradeInDetail> {
  return api.authGet<AdminTradeInDetail>(`/admin/trade-ins/${id}`);
}

/** The Reverb product and sold median for a trade-in's guitar, matched like a deal-finder listing. */
export async function getTradeInSoldPrice(id: string): Promise<TradeInSoldPrice> {
  return api.authGet<TradeInSoldPrice>(`/admin/trade-ins/${id}/sold-price`);
}

/** Tie a trade-in's brand + model to a Reverb product (pasted link, or its current match confirmed). */
export async function setTradeInProduct(id: string, target: ProductTarget): Promise<TradeInSoldPrice> {
  return api.authPost<TradeInSoldPrice>(`/admin/trade-ins/${id}/product`, target);
}

export async function adminCreateTradeInOffer(id: string, cashOffer: number, storeCreditOffer: number, expirationDays: number): Promise<{ id: string }> {
  return api.authPost(`/admin/trade-ins/${id}/offer`, { cashOffer, storeCreditOffer, expirationDays });
}

/** Posts one shipping PDF for a trade-in: the prepaid label, or the customs forms that go with it. */
async function uploadTradeInPdf<T>(id: string, kind: 'label' | 'customs', file: File): Promise<T> {
  const token = getToken();
  const headers: Record<string, string> = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  const fd = new FormData();
  fd.append(kind, file);
  const response = await fetch(`${API_BASE_URL}/admin/trade-ins/${id}/${kind}`, {
    method: 'POST', body: fd, headers,
  });
  if (!response.ok) {
    const errBody = await response.json().catch(() => ({}));
    throw new ApiError(errBody.error || 'Upload failed', response.status);
  }
  return response.json();
}

export async function adminUploadTradeInLabel(id: string, file: File): Promise<{ labelUrl: string }> {
  return uploadTradeInPdf(id, 'label', file);
}

export async function adminUploadTradeInCustoms(id: string, file: File): Promise<{ customsUrl: string }> {
  return uploadTradeInPdf(id, 'customs', file);
}

export async function adminRemoveTradeInCustoms(id: string): Promise<void> {
  await api.authDelete(`/admin/trade-ins/${id}/customs`);
}

export async function adminRemoveTradeInLabel(id: string): Promise<void> {
  await api.authDelete(`/admin/trade-ins/${id}/label`);
}

export async function adminResendTradeInLabelEmail(id: string): Promise<{ sentTo: string }> {
  return api.authPost<{ sentTo: string }>(`/admin/trade-ins/${id}/label-email`);
}

export async function adminUndoTradeInReceived(id: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/undo-received`);
}

export async function adminMarkTradeInReceived(id: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/mark-received`);
}

export async function adminMarkTradeInInspected(id: string, notes?: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/mark-inspected`, { notes });
}

export async function adminCompleteTradeIn(id: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/complete`);
}

export async function adminMarkTradeInPaid(id: string, paypalTransactionId?: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/mark-paid`, { paypalTransactionId });
}

export async function adminCancelTradeIn(id: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/cancel`);
}

export async function adminEditTradeIn(
  id: string,
  edits: { brand?: string; model?: string; condition?: string; notes?: string }
): Promise<void> {
  await api.authPatch(`/admin/trade-ins/${id}`, edits);
}

export async function adminDeleteTradeIn(id: string): Promise<void> {
  await api.authDelete(`/admin/trade-ins/${id}`);
}

export async function adminRejectTradeIn(id: string, reason?: string): Promise<void> {
  await api.authPost(`/admin/trade-ins/${id}/reject`, { reason });
}

// Store credit API
export async function getMyStoreCredit(): Promise<StoreCreditDto> {
  return api.authGet<StoreCreditDto>('/store-credit/me');
}

// Reservations API
import type {
  AdminReservation,
  ReservationSummary,
  ListingReservationState,
  DepositDetails,
  CreateReservationPayload,
  UpdateReservationPayload,
} from './types/reservation';

export async function getAdminReservations(opts: {
  status?: string;
  type?: string;
  activeOnly?: boolean;
} = {}): Promise<AdminReservation[]> {
  const params = new URLSearchParams();
  if (opts.status) params.set('status', opts.status);
  if (opts.type) params.set('type', opts.type);
  params.set('activeOnly', String(opts.activeOnly ?? true));
  return api.authGet<AdminReservation[]>(`/admin/reservations?${params}`);
}

export async function getReservationSummary(): Promise<ReservationSummary> {
  return api.authGet<ReservationSummary>('/admin/reservations/summary');
}

export async function createReservation(payload: CreateReservationPayload): Promise<AdminReservation> {
  return api.authPost<AdminReservation>('/admin/reservations', payload);
}

export async function updateReservation(
  id: string,
  payload: UpdateReservationPayload
): Promise<AdminReservation> {
  return api.authPut<AdminReservation>(`/admin/reservations/${id}`, payload);
}

export async function extendReservation(id: string, days: number): Promise<AdminReservation> {
  return api.authPost<AdminReservation>(`/admin/reservations/${id}/extend`, { days });
}

export async function markReservationDepositPaid(
  id: string,
  amount: number,
  paidAt: string | null,
  method: string
): Promise<AdminReservation> {
  return api.authPost<AdminReservation>(`/admin/reservations/${id}/mark-deposit-paid`, {
    amount,
    paidAt,
    method,
  });
}

export async function cancelReservation(
  id: string,
  reason: string,
  note: string | null,
  acknowledgeManualRefund: boolean
): Promise<AdminReservation> {
  return api.authPost<AdminReservation>(`/admin/reservations/${id}/cancel`, {
    reason,
    note,
    acknowledgeManualRefund,
  });
}

export async function convertReservationToSale(id: string): Promise<AdminReservation> {
  return api.authPost<AdminReservation>(`/admin/reservations/${id}/convert-to-sale`);
}

export async function migrateLegacyPending(): Promise<{
  success: boolean;
  found: number;
  created: number;
  skipped: number;
  errors: string[];
}> {
  return api.authPost('/admin/reservations/migrate-legacy-pending');
}

/**
 * Reservation state for a listing, from the caller's perspective.
 * Non-holders only ever receive the anonymous shape.
 */
export async function getListingReservation(listingId: string): Promise<ListingReservationState> {
  return api.authGet<ListingReservationState>(`/reservations/listing/${listingId}`);
}

// Deposit checkout
export async function getDepositDetails(reservationId: string): Promise<DepositDetails> {
  return api.authGet<DepositDetails>(`/checkout/deposit/${reservationId}`);
}

export async function createDepositStripeSession(
  reservationId: string
): Promise<{ sessionUrl: string; sessionId: string }> {
  return api.authPost(`/checkout/deposit/${reservationId}/stripe`);
}

export async function completeDepositStripe(
  reservationId: string,
  sessionId: string
): Promise<{ success: boolean; orderId: string; deposit_paid: number; balance_due: number }> {
  return api.authPost(`/checkout/deposit/${reservationId}/stripe/complete`, { sessionId });
}

export async function createDepositPayPalOrder(reservationId: string): Promise<{ orderId: string }> {
  return api.authPost(`/checkout/deposit/${reservationId}/paypal/create`);
}

export async function captureDepositPayPalOrder(
  reservationId: string,
  orderId: string
): Promise<{ success: boolean; orderId: string; deposit_paid: number; balance_due: number }> {
  return api.authPost(`/checkout/deposit/${reservationId}/paypal/capture`, { orderId });
}

// Admin activity feed API
export interface AdminActivityEntry {
  id: string;
  userId: string;
  userName: string;
  userEmail: string | null;
  type: string;
  description: string;
  listingId: string | null;
  createdAt: string;
}

export interface AdminActivityPage {
  items: AdminActivityEntry[];
  total: number;
  page: number;
  perPage: number;
}

export async function getAdminActivity(opts: {
  type?: string;
  userId?: string;
  sort?: string;
  page?: number;
  perPage?: number;
  includeAdmin?: boolean;
} = {}): Promise<AdminActivityPage> {
  const params = new URLSearchParams();
  if (opts.type) params.set('type', opts.type);
  if (opts.userId) params.set('userId', opts.userId);
  if (opts.sort) params.set('sort', opts.sort);
  params.set('page', String(opts.page ?? 1));
  params.set('perPage', String(opts.perPage ?? 50));
  if (opts.includeAdmin) params.set('includeAdmin', 'true');
  return api.authGet<AdminActivityPage>(`/admin/activity?${params}`);
}

export default api;

// Admin analytics
export interface ViewAnalytics {
  days: number;
  totals: {
    today: number;
    last_7_days: number;
    in_range: number;
    all_time: number;
    listings_viewed: number;
  };
  /** One entry per UTC day in the range, oldest first, zeros included. */
  daily: { date: string; views: number }[];
  top_listings: {
    id: string;
    listing_title: string;
    image: string | null;
    price: number;
    disabled: boolean;
    views: number;
    all_time_views: number;
    watchers: number;
  }[];
}

export async function getViewAnalytics(days: number): Promise<ViewAnalytics> {
  return api.authGet<ViewAnalytics>(`/admin/analytics/views?days=${days}`);
}

export interface SourceAnalytics {
  days: number;
  total: number;
  today: number;
  /** Most visits first. `source` is a key such as "tiktok", "direct" or "reddit.com". */
  sources: { source: string; visits: number; accounts: number; orders: number; revenue: number }[];
}

export interface SourcePerson {
  id: string;
  full_name: string;
  email: string | null;
}

/** One source in detail. Sign-ups and orders are traced from the day that was added. */
export interface SourceDetail {
  source: string;
  days: number;
  daily: { date: string; visits: number }[];
  /** Newest first, at most 50. `user` is set once that visitor has an account. */
  recent_visits: { at: string; user: SourcePerson | null }[];
  accounts: (SourcePerson & { created_at: string; email_verified: boolean })[];
  orders: {
    id: string;
    created_at: string;
    total: number;
    status: string;
    items: string[];
    buyer: SourcePerson | null;
  }[];
}

export async function getSourceDetail(source: string, days: number): Promise<SourceDetail> {
  return api.authGet<SourceDetail>(`/admin/analytics/sources/${encodeURIComponent(source)}?days=${days}`);
}

export async function getSourceAnalytics(days: number): Promise<SourceAnalytics> {
  return api.authGet<SourceAnalytics>(`/admin/analytics/sources?days=${days}`);
}

export interface SalesBucket {
  sales: number;
  revenue: number;
  profit: number;
  average_profit: number;
}

/** When and where guitars sell, from the finance transactions. Trades count as sales. */
export interface SalesAnalytics {
  /** The year asked for, or null for everything on record. */
  year: number | null;
  /** Every year with a sale, ascending. */
  years: number[];
  totals: SalesBucket;
  average_sale_price: number;
  /** Monday (1) to Sunday (7). */
  by_weekday: { weekday: number; totals: SalesBucket }[];
  /**
   * January (1) to December (12). `occurrences` is how many times the month falls inside
   * the period covered; the per-year figures divide by it so months compare fairly.
   */
  by_month: {
    month: number;
    totals: SalesBucket;
    occurrences: number;
    sales_per_year: number;
    profit_per_year: number;
  }[];
  by_year_month: { year: number; month: number; totals: SalesBucket }[];
  by_channel: { channel: string; totals: SalesBucket }[];
  /** `max` is exclusive; null on the open-ended top band. */
  by_price_band: { min: number; max: number | null; totals: SalesBucket; margin: number }[];
}

export async function getSalesAnalytics(year: number | null): Promise<SalesAnalytics> {
  return api.authGet<SalesAnalytics>(`/admin/analytics/sales${year ? `?year=${year}` : ''}`);
}
