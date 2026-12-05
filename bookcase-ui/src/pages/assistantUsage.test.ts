import { describe, expect, it } from 'vitest';
import { failureText, formatUsageLine, scoreColor } from './assistantUsage';

const line = (calls: number, input: number, output: number, costUsd: number | null) => ({
  provider: 'Anthropic', model: 'm', calls, inputTokens: input, outputTokens: output, costUsd,
});

describe('formatUsageLine', () => {
  it('totals the lines with grouped numbers and a two-place cost', () => {
    expect(formatUsageLine([line(10, 80000, 6000, 0.3), line(2, 4210, 120, 0.051)]))
      .toBe('This month: 12 calls, 84,210 in / 6,120 out tokens, about $0.35');
  });

  it('says call for one and leaves the cost out when nothing is priced', () => {
    expect(formatUsageLine([line(1, 10, 5, null)]))
      .toBe('This month: 1 call, 10 in / 5 out tokens (1 model without a price in AI:Prices)');
  });

  it('counts the unpriced models beside a partial cost', () => {
    expect(formatUsageLine([line(1, 1, 1, 0.5), line(1, 1, 1, null), line(1, 1, 1, null)]))
      .toBe('This month: 3 calls, 3 in / 3 out tokens, about $0.50 (2 models without a price in AI:Prices)');
  });

  it.each([[0.125, '0.13'], [0.005, '0.01'], [1.005, '1.01'], [2.675, '2.68'], [0.004, '0.00']])('rounds a cost of %s to $%s', (cost, text) => {
    expect(formatUsageLine([line(1, 1, 1, cost)])).toContain(`about $${text}`);
  });

  it('reads an empty month as zeros', () => {
    expect(formatUsageLine([])).toBe('This month: 0 calls, 0 in / 0 out tokens');
  });

  it('reads string numbers from the wire', () => {
    expect(formatUsageLine([{ ...line(0, 0, 0, null), calls: '2', inputTokens: '1500', outputTokens: '3', costUsd: '1.5' }]))
      .toBe('This month: 2 calls, 1,500 in / 3 out tokens, about $1.50');
  });
});

describe('scoreColor', () => {
  it.each([[10, 'success'], [7, 'success'], [6, 'warning'], [4, 'warning'], [3, 'error'], [0, 'error']])('scores %i as %s', (score, color) => {
    expect(scoreColor(score)).toBe(color);
  });
});

describe('failureText', () => {
  it('uses the problem detail, else the status', () => {
    expect(failureText({ detail: 'No provider.' }, 503)).toBe('AI request failed: No provider.');
    expect(failureText(undefined, 502)).toBe('AI request failed: the server answered 502');
  });
});
