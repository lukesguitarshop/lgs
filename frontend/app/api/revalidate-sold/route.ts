import { revalidatePath } from 'next/cache';
import { NextResponse } from 'next/server';

const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL || 'https://guitar-price-api.fly.dev/api';

// The /sold page caches its fetch of the whole archive, which otherwise leaves a deleted or
// re-enabled guitar on the page until the window expires. Admin actions that change what is
// sold call this to drop the cached page immediately.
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

  revalidatePath('/sold');
  return NextResponse.json({ revalidated: true });
}
