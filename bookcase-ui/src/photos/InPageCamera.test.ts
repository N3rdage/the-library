import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createBookcaseVuetify } from '../theme/vuetify';
import InPageCamera from './InPageCamera.vue';
import * as camera from './camera';

enableAutoUnmount(afterEach);

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const stop = vi.fn();
const capture = vi.fn();

beforeEach(() => {
  stop.mockReset();
  capture.mockReset().mockImplementation(() => Promise.resolve(new Blob(['shot'])));
  vi.spyOn(camera, 'startCamera').mockResolvedValue({ capture, stop });
  Object.defineProperty(navigator, 'mediaDevices', { value: { getUserMedia: vi.fn() }, configurable: true });
});

async function show(props: Partial<{ multiple: boolean; limit: number }> = {}) {
  const page = mount(InPageCamera, {
    props: { modelValue: true, ...props },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return page;
}

describe('InPageCamera', () => {
  it('emits the captured photo and closes after one when single', async () => {
    const page = await show();

    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();

    expect(page.emitted('captured')).toHaveLength(1);
    expect(page.emitted('captured')![0]![0]).toBeInstanceOf(Blob);
    expect(page.emitted('update:modelValue')!.at(-1)).toEqual([false]);
  });

  it('stays open for several photos and counts them when multiple', async () => {
    const page = await show({ multiple: true });

    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();

    expect(page.emitted('captured')).toHaveLength(2);
    expect(page.emitted('update:modelValue')).toBeUndefined();
    expect(page.get('[data-test="camera-count"]').text()).toBe('2 photos taken');
  });

  it('closes once the limit is reached', async () => {
    const page = await show({ multiple: true, limit: 2 });

    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();
    expect(page.emitted('update:modelValue')).toBeUndefined();
    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();

    expect(page.emitted('update:modelValue')!.at(-1)).toEqual([false]);
  });

  it('releases the camera when closed with Done', async () => {
    const page = await show({ multiple: true });

    await page.get('[data-test="camera-done"]').trigger('click');
    await page.setProps({ modelValue: false });

    expect(stop).toHaveBeenCalled();
  });

  it('releases a camera that finishes starting after the page is gone', async () => {
    let finish!: (value: camera.Camera) => void;
    vi.mocked(camera.startCamera).mockReturnValue(new Promise((resolve) => (finish = resolve)));
    const page = await show();

    page.unmount();
    finish({ capture, stop });
    await flushPromises();

    expect(stop).toHaveBeenCalled();
  });

  it('says it is unavailable when the camera cannot start', async () => {
    vi.mocked(camera.startCamera).mockRejectedValue(new Error('denied'));
    const page = await show();

    expect(page.emitted('unavailable')).toHaveLength(1);
    expect(page.emitted('update:modelValue')!.at(-1)).toEqual([false]);
  });

  it('says it is unavailable when the browser has no camera API', async () => {
    Object.defineProperty(navigator, 'mediaDevices', { value: undefined, configurable: true });
    const page = await show();

    expect(page.emitted('unavailable')).toHaveLength(1);
    expect(camera.startCamera).not.toHaveBeenCalled();
  });
});
