import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createBookcaseVuetify } from '../theme/vuetify';
import PhotoSourceButtons from './PhotoSourceButtons.vue';
import * as camera from './camera';

enableAutoUnmount(afterEach);

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

beforeEach(() => {
  vi.spyOn(camera, 'startCamera').mockResolvedValue({
    capture: () => Promise.resolve(new Blob(['shot'])),
    stop: vi.fn(),
  });
  Object.defineProperty(navigator, 'mediaDevices', { value: { getUserMedia: vi.fn() }, configurable: true });
});

function mountButtons(props: Partial<{ multiple: boolean; disabled: boolean }> = {}) {
  return mount(PhotoSourceButtons, {
    props: { testId: 'pic', takeLabel: 'Take a photo', chooseLabel: 'Choose an image', ...props },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
}

describe('PhotoSourceButtons', () => {
  it('has a camera input and a plain image input', () => {
    const page = mountButtons();

    const camera = page.get('[data-test="pic"]');
    expect(camera.attributes('accept')).toBe('image/*');
    expect(camera.attributes('capture')).toBe('environment');

    const gallery = page.get('[data-test="pic-gallery"]');
    expect(gallery.attributes('accept')).toBe('image/*');
    expect(gallery.attributes('capture')).toBeUndefined();
  });

  it('opens the in-page camera from Take and the plain input from Choose', async () => {
    const page = mountButtons();
    const cameraClick = vi.spyOn(page.get('[data-test="pic"]').element as HTMLInputElement, 'click');
    const galleryClick = vi.spyOn(page.get('[data-test="pic-gallery"]').element as HTMLInputElement, 'click');

    await page.get('[data-test="pic-take"]').trigger('click');
    await flushPromises();
    expect(page.find('[data-test="camera-capture"]').exists()).toBe(true);
    expect(cameraClick).not.toHaveBeenCalled();

    await page.get('[data-test="pic-choose"]').trigger('click');
    expect(galleryClick).toHaveBeenCalledOnce();
  });

  it('hands on each photo captured in the page', async () => {
    const page = mountButtons();

    await page.get('[data-test="pic-take"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();

    expect(page.emitted('captured')).toHaveLength(1);
    expect(page.emitted('captured')![0]![0]).toBeInstanceOf(Blob);
  });

  it('stays open for several photos only when multiple is set', async () => {
    const single = mountButtons();
    await single.get('[data-test="pic-take"]').trigger('click');
    await flushPromises();
    await single.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();
    expect(single.find('[data-test="camera-capture"]').exists()).toBe(false);

    const several = mountButtons({ multiple: true });
    await several.get('[data-test="pic-take"]').trigger('click');
    await flushPromises();
    await several.get('[data-test="camera-capture"]').trigger('click');
    await flushPromises();
    expect(several.find('[data-test="camera-capture"]').exists()).toBe(true);
  });

  it('falls back to the camera input when the in-page camera cannot open', async () => {
    vi.mocked(camera.startCamera).mockRejectedValue(new Error('denied'));
    const page = mountButtons();
    const cameraClick = vi.spyOn(page.get('[data-test="pic"]').element as HTMLInputElement, 'click');

    await page.get('[data-test="pic-take"]').trigger('click');
    await flushPromises();

    expect(cameraClick).toHaveBeenCalledOnce();
    expect(page.find('[data-test="camera-capture"]').exists()).toBe(false);
  });

  it('hands on the change event from either input', async () => {
    const page = mountButtons();

    await page.get('[data-test="pic"]').trigger('change');
    await page.get('[data-test="pic-gallery"]').trigger('change');

    expect(page.emitted('change')).toHaveLength(2);
  });

  it('lets both inputs take several images when multiple is set', () => {
    const page = mountButtons({ multiple: true });

    expect(page.get('[data-test="pic"]').attributes('multiple')).toBeDefined();
    expect(page.get('[data-test="pic-gallery"]').attributes('multiple')).toBeDefined();
  });

  it('disables both buttons together', () => {
    const page = mountButtons({ disabled: true });

    expect(page.get('[data-test="pic-take"]').attributes('disabled')).toBeDefined();
    expect(page.get('[data-test="pic-choose"]').attributes('disabled')).toBeDefined();
  });
});
