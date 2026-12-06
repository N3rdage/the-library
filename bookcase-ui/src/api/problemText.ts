import type { components } from './schema';

type Problem = components['schemas']['HttpValidationProblemDetails'];

// The readable text of a problem response: its field errors, else its detail.
export function problemText(error: unknown): string {
  const problem = error as (Problem & { detail?: string | null }) | undefined;
  const fields = Object.values(problem?.errors ?? {}).flat().join(' ');
  return fields || problem?.detail || '';
}
