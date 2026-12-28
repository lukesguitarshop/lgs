import { api, ApiError, API_BASE_URL } from './api';
import { getToken } from './auth';

export interface Receipt {
  id: string;
  fileName: string;
  contentType: string;
  size: number;
  uploadedAt: string;
}

export const RECEIPT_ACCEPT = 'application/pdf,image/jpeg,image/png,image/webp,image/gif';
export const RECEIPT_MAX_BYTES = 8 * 1024 * 1024;

const path = (transactionId: string) => `/admin/transactions/${transactionId}/receipts`;

async function send(endpoint: string, init: RequestInit, fallback: string): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${endpoint}`, { ...init, headers: { Authorization: `Bearer ${getToken() ?? ''}` } });
  } catch {
    throw new ApiError("Couldn't reach the server. Check your connection and try again.");
  }
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new ApiError(body.error || (response.status === 413 ? 'Receipts must be under 8MB' : fallback), response.status);
  }
  return response;
}

export const listReceipts = (transactionId: string) => api.authGet<Receipt[]>(path(transactionId));

export async function uploadReceipt(transactionId: string, file: File): Promise<Receipt> {
  if (file.size > RECEIPT_MAX_BYTES) throw new ApiError('Receipts must be under 8MB');
  const body = new FormData();
  body.append('file', file);
  return (await send(path(transactionId), { method: 'POST', body }, 'The receipt was not uploaded')).json();
}

/** The file itself. It needs the admin's token, so a plain link to it would not open. */
export async function fetchReceipt(transactionId: string, receiptId: string): Promise<Blob> {
  return (await send(`${path(transactionId)}/${receiptId}`, {}, 'The receipt could not be opened')).blob();
}

export const deleteReceipt = (transactionId: string, receiptId: string) =>
  api.authDelete(`${path(transactionId)}/${receiptId}`);
