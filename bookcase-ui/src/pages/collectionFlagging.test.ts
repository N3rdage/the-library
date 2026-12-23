import { describe, expect, it, vi } from 'vitest';
import type { ApiClient } from '../api/client';
import { runCollectionFlagging } from './collectionFlagging';

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}
const batch = (checkedCount: number, flaggedCount: number, lastBookId: number, hasMore: boolean) =>
  answer(200, { checkedCount, flaggedCount, lastBookId, hasMore });

function setup(...replies: unknown[]) {
  const post = vi.fn();
  for (const r of replies) post.mockResolvedValueOnce(r);
  const sleep = vi.fn().mockResolvedValue(undefined);
  const client = { POST: post } as unknown as ApiClient;
  const run = (shouldStop: () => boolean = () => false) =>
    runCollectionFlagging({ client, shouldStop, onProgress: () => {}, sleep });
  return { post, sleep, run };
}
const bodies = (post: ReturnType<typeof vi.fn>) => post.mock.calls.map((c) => c[1].body.afterId);

describe('runCollectionFlagging', () => {
  it('walks the batches by lastBookId, sums the counts and stops when nothing is left', async () => {
    const { post, run } = setup(batch(50, 2, 50, true), batch(50, 3, 100, true), batch(20, 1, 120, false));
    const out = await run();
    expect(out).toEqual({ status: 'finished', progress: { checked: 120, flagged: 6 } });
    expect(bodies(post)).toEqual([null, 50, 100]);
  });

  it('paces batches with a sleep between them', async () => {
    const { sleep, run } = setup(batch(1, 0, 1, true), batch(1, 0, 2, false));
    await run();
    expect(sleep).toHaveBeenCalledTimes(1);
    expect(sleep.mock.calls[0]?.[0]).toBeGreaterThan(2000);
  });

  it('starts no new batch once asked to stop', async () => {
    const { post, run } = setup();
    let stop = false;
    post.mockImplementation(() => {
      stop = true;
      return Promise.resolve(batch(5, 1, 5, true));
    });
    const out = await run(() => stop);
    expect(out).toEqual({ status: 'stopped', progress: { checked: 5, flagged: 1 } });
    expect(post).toHaveBeenCalledTimes(1);
  });

  it.each([
    [503, 'No AI provider is set up.'],
    [502, 'The AI call failed.'],
    [500, 'The server answered 500.'],
  ])('stops on a %i, keeping the counts', async (status, message) => {
    const { run } = setup(batch(50, 2, 50, true), answer(status, {}));
    expect(await run()).toEqual({ status: 'failed', progress: { checked: 50, flagged: 2 }, message });
  });

  it('stops when the call throws', async () => {
    const { post, run } = setup();
    post.mockRejectedValueOnce(new Error('offline'));
    expect((await run()).status).toBe('failed');
  });

  it('waits on a 429 and retries the same afterId', async () => {
    const { post, sleep, run } = setup(batch(50, 1, 50, true), answer(429, {}), batch(5, 0, 55, false));
    const out = await run();
    expect(out).toEqual({ status: 'finished', progress: { checked: 55, flagged: 1 } });
    expect(bodies(post)).toEqual([null, 50, 50]);
    expect(sleep).toHaveBeenCalledWith(30000);
  });

  it('gives up after three 429s in a row', async () => {
    const { post, run } = setup(answer(429, {}), answer(429, {}), answer(429, {}), answer(429, {}));
    expect((await run()).status).toBe('failed');
    expect(post).toHaveBeenCalledTimes(4);
  });
});
