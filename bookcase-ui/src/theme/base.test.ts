import { describe, expect, it } from 'vitest';
import css from './base.css?raw';

// jsdom does no layout, so a test cannot measure that a wrapped hint clears the
// next field's floating label. It reads base.css and asserts the rule that keeps
// room below a field's messages whatever their number of lines.

function declarations(selector: string): Map<string, string> {
  const found = new Map<string, string>();
  for (const match of css.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    const selectors = (match[1] ?? '').split(',').map((s) => s.trim());
    if (!selectors.includes(selector)) continue;
    for (const line of (match[2] ?? '').split(';')) {
      const [name, value] = line.split(':').map((s) => s.trim());
      if (name && value) found.set(name, value);
    }
  }
  return found;
}

describe('field messages', () => {
  it('leave room below the last line for the floating label of the next field', () => {
    expect(declarations('.v-input .v-input__details').get('padding-bottom')).toBe('4px');
  });
});
