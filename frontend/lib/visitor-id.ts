const VISITOR_KEY = 'lgs:visitor-id';

/**
 * A random id this browser keeps for itself. It lets the server trace an account
 * created (or an order placed) here back to the link that brought the visitor in.
 * Null when storage is blocked; nothing is traced then.
 */
export function getVisitorId(): string | null {
  if (typeof window === 'undefined') return null;
  try {
    let id = window.localStorage.getItem(VISITOR_KEY);
    if (!id) {
      id =
        typeof crypto.randomUUID === 'function'
          ? crypto.randomUUID()
          : Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('');
      window.localStorage.setItem(VISITOR_KEY, id);
    }
    return id;
  } catch {
    return null;
  }
}
