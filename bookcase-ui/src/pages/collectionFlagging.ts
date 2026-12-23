import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';

type FlagResponse = components['schemas']['FlagCollectionsResponse'];

export interface FlagProgress {
  checked: number;
  flagged: number;
}

export interface FlagRunOptions {
  client: ApiClient;
  /** True once the user asked to stop; read before each batch. */
  shouldStop: () => boolean;
  onProgress: (progress: FlagProgress) => void;
  /** Called with true while waiting out a rate limit, false after. */
  onWaiting?: (waiting: boolean) => void;
  sleep?: (ms: number) => Promise<void>;
}

export type FlagOutcome =
  | { status: 'finished' | 'stopped'; progress: FlagProgress }
  | { status: 'failed'; progress: FlagProgress; message: string };

// 20 AI calls a minute are allowed: one batch every 3 seconds stays under it.
export const BATCH_SPACING_MS = 3000;
export const RATE_LIMIT_WAIT_MS = 30000;
export const MAX_RATE_LIMIT_RETRIES = 3;

const realSleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

function failureMessage(status: number): string {
  if (status === 503) return 'No AI provider is set up.';
  if (status === 502) return 'The AI call failed.';
  return `The server answered ${status}.`;
}

/** Runs the AI collection flagging over the library, one batch at a time. */
export async function runCollectionFlagging(options: FlagRunOptions): Promise<FlagOutcome> {
  const sleep = options.sleep ?? realSleep;
  const progress: FlagProgress = { checked: 0, flagged: 0 };
  let afterId: number | null = null;
  let retries = 0;
  let lastStart: number | null = null;

  while (!options.shouldStop()) {
    if (lastStart !== null) {
      const wait = BATCH_SPACING_MS - (Date.now() - lastStart);
      if (wait > 0) await sleep(wait);
      if (options.shouldStop()) break;
    }
    lastStart = Date.now();

    let status: number;
    try {
      const result: { data?: FlagResponse; response: Response } = await options.client.POST(
        '/api/recon/collections/flag',
        { body: { afterId } },
      );
      const { data, response } = result;
      status = response.status;
      if (data) {
        retries = 0;
        progress.checked += Number(data.checkedCount);
        progress.flagged += Number(data.flaggedCount);
        options.onProgress({ ...progress });
        if (!data.hasMore) return { status: 'finished', progress };
        afterId = data.lastBookId == null ? null : Number(data.lastBookId);
        continue;
      }
    } catch {
      return { status: 'failed', progress, message: 'Could not reach the server.' };
    }

    if (status !== 429) return { status: 'failed', progress, message: failureMessage(status) };
    if (retries >= MAX_RATE_LIMIT_RETRIES) {
      return { status: 'failed', progress, message: 'The AI is rate limited. Try again in a few minutes.' };
    }
    retries += 1;
    options.onWaiting?.(true);
    await sleep(RATE_LIMIT_WAIT_MS);
    options.onWaiting?.(false);
    lastStart = null;
  }
  return { status: 'stopped', progress };
}
