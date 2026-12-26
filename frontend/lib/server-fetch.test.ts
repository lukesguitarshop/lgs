import { afterEach, describe, expect, it, vi } from 'vitest';
import { readApi, readApiList } from './server-fetch';

const answer = (status: number, body?: unknown) =>
  vi.stubGlobal('fetch', vi.fn(async () => new Response(body === undefined ? null : JSON.stringify(body), { status })));

afterEach(() => {
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

describe('server reads', () => {
  it('tells "not there" apart from "the API is down"', async () => {
    answer(404);
    expect(await readApi('/listings/x', { revalidate: 1 })).toBeNull();
    answer(500);
    await expect(readApi('/listings/x', { revalidate: 1 })).rejects.toThrow('500');
  });

  it('never passes an outage off as an empty shop, except during a build', async () => {
    answer(503);
    await expect(readApiList('/listings', { revalidate: 1 })).rejects.toThrow('503');
    vi.stubEnv('NEXT_PHASE', 'phase-production-build');
    vi.spyOn(console, 'error').mockImplementation(() => {});
    expect(await readApiList('/listings', { revalidate: 1 })).toEqual([]);
  });
});
