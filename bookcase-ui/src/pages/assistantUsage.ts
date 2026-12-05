import type { components } from '../api/schema';

type AiUsageLine = components['schemas']['AiUsageLine'];

const count = (value: number): string => value.toLocaleString('en-US');
const plural = (n: number, one: string, many: string): string => (n === 1 ? one : many);

// Two places, halves away from zero as .NET's {0:0.00} rounds a decimal; toFixed can round a half down.
export function roundHalfAwayFromZero(value: number): number {
  return (Math.sign(value) * Math.round((Math.abs(value) + Number.EPSILON) * 100)) / 100;
}

// The one-line reading of this month's usage, totalled across providers, as the
// Blazor assistant page words it.
export function formatUsageLine(lines: readonly AiUsageLine[]): string {
  const calls = lines.reduce((sum, l) => sum + Number(l.calls), 0);
  const input = lines.reduce((sum, l) => sum + Number(l.inputTokens), 0);
  const output = lines.reduce((sum, l) => sum + Number(l.outputTokens), 0);
  let text = `This month: ${count(calls)} ${plural(calls, 'call', 'calls')}, ${count(input)} in / ${count(output)} out tokens`;

  const priced = lines.filter((l) => l.costUsd !== null);
  if (priced.length > 0) text += `, about $${roundHalfAwayFromZero(priced.reduce((sum, l) => sum + Number(l.costUsd), 0)).toFixed(2)}`;

  const unpriced = lines.length - priced.length;
  if (unpriced > 0) text += ` (${unpriced} ${plural(unpriced, 'model', 'models')} without a price in AI:Prices)`;
  return text;
}

// The score badge colour: green from 7, amber from 4, red below.
export function scoreColor(score: number): 'success' | 'warning' | 'error' {
  return score >= 7 ? 'success' : score >= 4 ? 'warning' : 'error';
}

export function failureText(error: unknown, status: number): string {
  const problem = error as { detail?: string | null } | undefined;
  return `AI request failed: ${problem?.detail || `the server answered ${status}`}`;
}
