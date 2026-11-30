import { describe, it, expect, beforeEach, vi } from 'vitest';

// auth.ts talks to the browser globals directly; vitest runs in the node
// environment here, so stand up minimal Storage implementations first.
class MemoryStorage implements Storage {
  private data = new Map<string, string>();
  get length() {
    return this.data.size;
  }
  clear() {
    this.data.clear();
  }
  getItem(key: string) {
    return this.data.get(key) ?? null;
  }
  key(index: number) {
    return Array.from(this.data.keys())[index] ?? null;
  }
  removeItem(key: string) {
    this.data.delete(key);
  }
  setItem(key: string, value: string) {
    this.data.set(key, value);
  }
}

vi.stubGlobal('window', globalThis);
vi.stubGlobal('localStorage', new MemoryStorage());
vi.stubGlobal('sessionStorage', new MemoryStorage());

const authModule = await import('./auth');
const { ApiError } = await import('./api');
const {
  getToken,
  setToken,
  getStoredUser,
  setStoredUser,
  logout,
  startImpersonation,
  endImpersonation,
  isImpersonating,
  isImpersonationExpired,
  getImpersonation,
} = authModule;

const inAnHour = () => new Date(Date.now() + 3600_000).toISOString();
const anHourAgo = () => new Date(Date.now() - 3600_000).toISOString();

const customer = {
  id: 'cust-1',
  email: 'customer@example.com',
  fullName: 'Casey Customer',
  createdAt: '2026-08-01T00:00:00Z',
  isGuest: false,
  isAdmin: false,
  emailVerified: true,
};

const admin = { ...customer, id: 'admin-1', email: 'luke@example.com', fullName: 'Luke', isAdmin: true };

describe('impersonation session storage', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    setToken('admin-token');
    setStoredUser(admin);
  });

  it('reads the admin session when not impersonating', () => {
    expect(isImpersonating()).toBe(false);
    expect(getToken()).toBe('admin-token');
    expect(getStoredUser()?.id).toBe('admin-1');
  });

  it('reads the customer session while impersonating', () => {
    startImpersonation('customer-token', customer, '2026-08-05T12:00:00Z');

    expect(isImpersonating()).toBe(true);
    expect(getToken()).toBe('customer-token');
    expect(getStoredUser()?.id).toBe('cust-1');
    expect(getImpersonation()).toEqual({
      userName: 'Casey Customer',
      userEmail: 'customer@example.com',
      expiresAt: '2026-08-05T12:00:00Z',
    });
  });

  it('leaves the admin session in localStorage untouched', () => {
    startImpersonation('customer-token', customer, '2026-08-05T12:00:00Z');

    expect(localStorage.getItem('auth_token')).toBe('admin-token');
  });

  it('restores the admin session when impersonation ends', () => {
    startImpersonation('customer-token', customer, '2026-08-05T12:00:00Z');
    endImpersonation();

    expect(isImpersonating()).toBe(false);
    expect(getToken()).toBe('admin-token');
    expect(getStoredUser()?.id).toBe('admin-1');
  });

  it('logging out of an impersonated tab only ends the impersonation', () => {
    startImpersonation('customer-token', customer, '2026-08-05T12:00:00Z');
    logout();

    expect(isImpersonating()).toBe(false);
    expect(getToken()).toBe('admin-token');
  });

  it('logging out of a normal tab clears the admin session', () => {
    logout();

    expect(getToken()).toBeNull();
    expect(getStoredUser()).toBeNull();
  });

  it('reports expiry from the token timestamp, not from API failures', () => {
    expect(isImpersonationExpired()).toBe(false); // not impersonating at all

    startImpersonation('customer-token', customer, inAnHour());
    expect(isImpersonationExpired()).toBe(false);

    startImpersonation('customer-token', customer, anHourAgo());
    expect(isImpersonationExpired()).toBe(true);
  });

  it('treats a missing or unparseable expiry as not expired', () => {
    startImpersonation('customer-token', customer, '');
    expect(isImpersonationExpired()).toBe(false);

    startImpersonation('customer-token', customer, 'not-a-date');
    expect(isImpersonationExpired()).toBe(false);
  });

  it('writes during impersonation do not overwrite the admin session', () => {
    startImpersonation('customer-token', customer, '2026-08-05T12:00:00Z');
    setToken('refreshed-customer-token');

    expect(sessionStorage.getItem('auth_token')).toBe('refreshed-customer-token');
    expect(localStorage.getItem('auth_token')).toBe('admin-token');
  });
});

describe('keeping a sign-in alive', () => {
  const { isSessionEndedError, renewSessionIfDue } = authModule;
  const DAY = 24 * 60 * 60 * 1000;

  const respondWith = (status: number, body: unknown) =>
    vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } }));

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it('only treats the API rejecting the token as the end of a session', () => {
    expect(isSessionEndedError(new ApiError('Unauthorized', 401))).toBe(true);
    expect(isSessionEndedError(new ApiError('User not found', 404))).toBe(true);
    expect(isSessionEndedError(new ApiError("Couldn't reach the server."))).toBe(false);
    expect(isSessionEndedError(new ApiError('Bad gateway', 502))).toBe(false);
    expect(isSessionEndedError(new TypeError('Failed to fetch'))).toBe(false);
  });

  it('does not renew a token issued within the last day', async () => {
    const fetchMock = respondWith(200, { token: 'new', user: admin });
    vi.stubGlobal('fetch', fetchMock);
    setToken('fresh');
    await renewSessionIfDue();
    expect(fetchMock).not.toHaveBeenCalled();
    expect(getToken()).toBe('fresh');
  });

  it('swaps in a fresh token once the stored one is over a day old', async () => {
    const fetchMock = respondWith(200, { token: 'renewed', user: admin });
    vi.stubGlobal('fetch', fetchMock);
    setToken('old');
    localStorage.setItem('auth_token_renewed_at', String(Date.now() - 2 * DAY));
    await renewSessionIfDue();
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(getToken()).toBe('renewed');
    expect(getStoredUser()?.id).toBe('admin-1');
  });

  it('renews a token stored before renewal existed', async () => {
    vi.stubGlobal('fetch', respondWith(200, { token: 'renewed', user: admin }));
    localStorage.setItem('auth_token', 'legacy');
    await renewSessionIfDue();
    expect(getToken()).toBe('renewed');
  });

  it('keeps the current token when renewal fails', async () => {
    setToken('old');
    localStorage.setItem('auth_token_renewed_at', String(Date.now() - 2 * DAY));
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Failed to fetch'); }));
    await renewSessionIfDue();
    expect(getToken()).toBe('old');
    vi.stubGlobal('fetch', respondWith(404, { error: 'Not found' }));
    await renewSessionIfDue();
    expect(getToken()).toBe('old');
  });

  it('never renews an impersonation session', async () => {
    const fetchMock = respondWith(200, { token: 'renewed', user: customer });
    vi.stubGlobal('fetch', fetchMock);
    localStorage.setItem('auth_token', 'admin-token');
    startImpersonation('customer-token', customer, inAnHour());
    await renewSessionIfDue();
    expect(fetchMock).not.toHaveBeenCalled();
    expect(getToken()).toBe('customer-token');
  });
});
