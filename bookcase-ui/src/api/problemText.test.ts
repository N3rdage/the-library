import { describe, expect, it } from 'vitest';
import { problemText } from './problemText';

describe('problemText', () => {
  it('joins the field errors', () => {
    expect(problemText({ errors: { a: ['One.'], b: ['Two.'] } })).toBe('One. Two.');
  });

  it('falls back to the detail', () => {
    expect(problemText({ detail: 'Nope.' })).toBe('Nope.');
  });

  it('is empty for nothing', () => {
    expect(problemText(undefined)).toBe('');
  });
});
