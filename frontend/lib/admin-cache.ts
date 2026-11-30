import { useCallback, useState, type Dispatch, type SetStateAction } from 'react';

/**
 * Last-seen data for the admin screens, kept for the life of the tab.
 *
 * Every admin page fetches its own data when it mounts, so moving Listings -> Finances
 * -> Listings used to show a spinner and wait on the network each time, for data that
 * was on screen ten seconds earlier. With this, a page comes back showing what it had
 * and refreshes underneath: the fetch still runs on every mount, it just no longer
 * blocks the first paint.
 *
 * It is memory only (gone on reload, never shared between tabs, so an impersonation tab
 * cannot see it) and is emptied on sign-out.
 */
const cache = new Map<string, unknown>();

export function readAdminCache<T>(key: string): T | undefined {
  return cache.get(key) as T | undefined;
}

export function writeAdminCache<T>(key: string, value: T): void {
  cache.set(key, value);
}

export function clearAdminCache(): void {
  cache.clear();
}

/**
 * useState whose value survives the component unmounting. Every write goes through to
 * the cache, so local edits (a price change, a row removed) are what the page shows when
 * it is next opened, not the copy from before the edit.
 *
 * The third element says whether there was a cached value to start from, for pages that
 * show a full-page spinner only when they have nothing at all to show.
 */
export function useCachedState<T>(key: string, initial: T): [T, Dispatch<SetStateAction<T>>, boolean] {
  // The first value passed in, held for the life of the component (callers pass a fresh [] each render).
  const [fallback] = useState(initial);
  const start = (k: string) => ({
    key: k,
    value: cache.has(k) ? (cache.get(k) as T) : fallback,
    cached: cache.has(k),
  });

  const [entry, setEntry] = useState(() => start(key));

  // The same component can be reused for a different key (one user's page to another's).
  let current = entry;
  if (entry.key !== key) {
    current = start(key);
    setEntry(current);
  }

  const set = useCallback<Dispatch<SetStateAction<T>>>(
    (action) => {
      setEntry((prev) => {
        const base = prev.key === key ? prev.value : cache.has(key) ? (cache.get(key) as T) : fallback;
        const value = typeof action === 'function' ? (action as (previous: T) => T)(base) : action;
        const cached = prev.key === key ? prev.cached : cache.has(key);
        cache.set(key, value);
        return { key, value, cached };
      });
    },
    [key, fallback],
  );

  return [current.value, set, current.cached];
}
