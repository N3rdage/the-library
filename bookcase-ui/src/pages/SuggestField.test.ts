import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import SuggestField from './SuggestField.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

// jsdom has no visualViewport or ResizeObserver, which the menu overlay reads when it opens.
// They stay stubbed for the file, as the overlay still positions itself on a later frame.
vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });

function mountField(fetchSuggestions = vi.fn().mockResolvedValue(['Ann', 'Andy']), model: { modelValue?: string; names?: string[] } = {}) {
  const page = mount(SuggestField, {
    props: { fetchSuggestions, ...model },
    global: { plugins: [createBookcaseVuetify()] },
  });
  const box = page.getComponent({ name: 'VCombobox' });
  const items = () => (box.vm.$props as { items: string[] }).items;
  return { page, box, items, fetchSuggestions };
}

describe('SuggestField', () => {
  it('asks for suggestions 250 ms after the last keystroke and offers them', async () => {
    vi.useFakeTimers();
    try {
      const { box, items, fetchSuggestions } = mountField();

      box.vm.$emit('update:search', 'A');
      await vi.advanceTimersByTimeAsync(200);
      box.vm.$emit('update:search', 'An');
      await vi.advanceTimersByTimeAsync(200);
      expect(fetchSuggestions).not.toHaveBeenCalled();

      await vi.advanceTimersByTimeAsync(100);
      await flushPromises();

      expect(fetchSuggestions).toHaveBeenCalledOnce();
      expect(fetchSuggestions).toHaveBeenCalledWith('An');
      expect(items()).toEqual(['Ann', 'Andy']);
    } finally {
      vi.useRealTimers();
    }
  });

  it('drops an answer for text that has since changed and clears on empty text', async () => {
    vi.useFakeTimers();
    try {
      let release: (names: string[]) => void = () => undefined;
      const slow = vi.fn().mockReturnValue(new Promise<string[]>((resolve) => { release = resolve; }));
      const { box, items } = mountField(slow);

      box.vm.$emit('update:search', 'An');
      await vi.advanceTimersByTimeAsync(300);
      box.vm.$emit('update:search', '');
      release(['Ann']);
      await flushPromises();

      expect(items()).toEqual([]);
    } finally {
      vi.useRealTimers();
    }
  });

  it('shows no suggestions when the fetch fails', async () => {
    vi.useFakeTimers();
    try {
      const { box, items } = mountField(vi.fn().mockRejectedValue(new Error('offline')));

      box.vm.$emit('update:search', 'An');
      await vi.advanceTimersByTimeAsync(300);
      await flushPromises();

      expect(items()).toEqual([]);
    } finally {
      vi.useRealTimers();
    }
  });

  it('takes typed text as the value', async () => {
    const { page, box } = mountField();

    box.vm.$emit('update:search', 'Someone new');
    await flushPromises();

    expect(page.emitted('update:modelValue')?.at(-1)).toEqual(['Someone new']);
  });

  it('keeps a list of names when given a list', async () => {
    const { page, box } = mountField(undefined, { names: ['Ann'] });

    expect(box.props('multiple')).toBe(true);
    box.vm.$emit('update:modelValue', ['Ann', 'Bo']);
    await flushPromises();

    expect(page.emitted('update:names')?.at(-1)).toEqual([['Ann', 'Bo']]);
  });

  it('commits the text on Enter', async () => {
    const { page, box } = mountField();

    box.vm.$emit('update:modelValue', 'disco');
    await box.trigger('keydown', { key: 'Enter' });
    await flushPromises();

    expect(page.emitted('commit')).toEqual([['disco']]);
  });

  it('commits once with the text of a clicked suggestion', async () => {
    const page = mount(SuggestField, {
      attachTo: document.body,
      props: { fetchSuggestions: vi.fn().mockResolvedValue(['Ann', 'Andy']) },
      global: { plugins: [createBookcaseVuetify()] },
    });
    const box = page.getComponent({ name: 'VCombobox' });
    box.vm.$emit('update:search', 'An');
    await vi.waitFor(() => expect((box.vm.$props as { items: string[] }).items).toEqual(['Ann', 'Andy']));
    await box.get('input').trigger('focus');
    await box.get('input').trigger('mousedown');
    const item = await vi.waitFor(() => {
      const found = Array.from(document.body.querySelectorAll<HTMLElement>('.v-list-item')).find((e) => e.textContent?.includes('Andy'));
      expect(found).toBeTruthy();
      return found as HTMLElement;
    });
    item.click();
    await flushPromises();

    expect(page.emitted('commit')).toEqual([['Andy']]);
    expect(page.emitted('update:modelValue')?.at(-1)).toEqual(['Andy']);
  });
});
