import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import CollectionStateControl from './CollectionStateControl.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function mountControl(state: string | undefined, put = vi.fn().mockResolvedValue(answer(204))) {
  const control = mount(CollectionStateControl, {
    props: { bookId: 9, state: state as never, client: { PUT: put } as unknown as ApiClient },
    global: { plugins: [createBookcaseVuetify()] },
  });
  return { control, put };
}

const pressed = (control: ReturnType<typeof mount>) =>
  control.findAll('[data-test="choice"]').filter((b) => b.attributes('aria-pressed') === 'true').map((b) => b.attributes('data-choice'));

describe('CollectionStateControl', () => {
  it('offers the three choices and marks the current one', () => {
    const { control } = mountControl('Verified');

    expect(control.findAll('[data-test="choice"]').map((b) => b.text())).toEqual([
      'A collection, not verified yet',
      'A collection, and its works are right',
      'Not a collection',
    ]);
    expect(pressed(control)).toEqual(['Verified']);
  });

  it('marks no choice when nothing has been said, and says a suspicion is one', () => {
    expect(pressed(mountControl(undefined).control)).toEqual([]);
    const suspected = mountControl('Suspected').control;
    expect(pressed(suspected)).toEqual([]);
    expect(suspected.find('[data-test="suspected-note"]').exists()).toBe(true);
  });

  it('sends the choice and tells the parent', async () => {
    const { control, put } = mountControl('NotVerified');

    await control.get('[data-choice="NotACollection"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: 9 } },
      body: { state: 'NotACollection' },
    });
    expect(control.emitted('changed')).toEqual([['NotACollection']]);
  });

  it('shows a refusal and does not tell the parent', async () => {
    const { control } = mountControl('NotVerified', vi.fn().mockResolvedValue(answer(404, {})));

    await control.get('[data-choice="Verified"]').trigger('click');
    await flushPromises();

    expect(control.get('[data-test="choice-error"]').text()).toContain('404');
    expect(control.emitted('changed')).toBeUndefined();
  });
});
