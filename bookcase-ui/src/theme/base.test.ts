import { describe, expect, it } from 'vitest';
import css from './base.css?raw';

// jsdom does no layout, so a test cannot measure that a wrapped hint pushes the
// next field down. It reads base.css and asserts the rules that keep the
// messages area in the flow and free of a fixed height.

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
  it('grow the details area with the text instead of clipping it', () => {
    const details = declarations('.v-input .v-input__details');
    expect(details.get('height')).toBe('auto');
    expect(details.get('overflow')).toBe('visible');
  });

  it('stay in the flow and wrap', () => {
    const messages = declarations('.v-input .v-messages');
    expect(messages.get('height')).toBe('auto');
    expect(messages.get('position')).toBe('relative');
    expect(messages.get('overflow-wrap')).toBe('anywhere');
  });

  it('give a wrapped line room, and no fixed row stretches the field', () => {
    expect(declarations('.v-input .v-messages__message').get('line-height')).toBe('1.3');
    expect(declarations('.v-input--horizontal').get('grid-template-rows')).toBe('auto auto');
  });
});
