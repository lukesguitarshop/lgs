import { revalidatePath, revalidateTag } from 'next/cache';
import { NextResponse } from 'next/server';
import { listingTag } from '@/lib/server-fetch';

const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL || 'https://guitar-price-api.fly.dev/api';

// The home page, /sold and each guitar's page are cached, which would otherwise leave a sold,
// deleted or repriced guitar as it was until the window expires. Admin actions that change a
// guitar call this to drop those pages immediately; { listingId } names the guitar, if one.
//
// Admins only: the caller's sign-in token is checked with the API before anything is
// dropped. Left open, anyone could call this in a loop and make every visit to /sold
// re-fetch the whole archive from the API.
export async function POST(request: Request) {
  const authorization = request.headers.get('authorization');
  if (!authorization) {
    return NextResponse.json({ error: 'Authentication required' }, { status: 401 });
  }

  try {
    const me = await fetch(`${API_BASE_URL}/auth/me`, {
      headers: { Authorization: authorization },
      cache: 'no-store',
    });
    const user = me.ok ? await me.json() : null;
    if (!user?.isAdmin) {
      return NextResponse.json({ error: 'Admin access required' }, { status: 403 });
    }
  } catch {
    return NextResponse.json({ error: 'Could not verify the session' }, { status: 502 });
  }

  const body = await request.json().catch(() => null);
  const listingId = body?.listingId;
  if (typeof listingId === 'string' && /^[0-9a-f]{24}$/i.test(listingId)) {
    revalidateTag(listingTag(listingId), { expire: 0 });
  }
  revalidatePath('/');
  revalidatePath('/sold');
  return NextResponse.json({ revalidated: true });
}
