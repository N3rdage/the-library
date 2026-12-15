import { describe, expect, it, vi } from 'vitest';
import { mount } from '@vue/test-utils';
import { createBookcaseVuetify } from '../theme/vuetify';
import PhotoSourceButtons from './PhotoSourceButtons.vue';

function mountButtons(props: Partial<{ multiple: boolean; disabled: boolean }> = {}) {
  return mount(PhotoSourceButtons, {
    props: { testId: 'pic', takeLabel: 'Take a photo', chooseLabel: 'Choose an image', ...props },
    global: { plugins: [createBookcaseVuetify()] },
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

  it('opens the camera input from Take and the plain input from Choose', async () => {
    const page = mountButtons();
    const cameraClick = vi.spyOn(page.get('[data-test="pic"]').element as HTMLInputElement, 'click');
    const galleryClick = vi.spyOn(page.get('[data-test="pic-gallery"]').element as HTMLInputElement, 'click');

    await page.get('[data-test="pic-take"]').trigger('click');
    expect(cameraClick).toHaveBeenCalledOnce();
    expect(galleryClick).not.toHaveBeenCalled();

    await page.get('[data-test="pic-choose"]').trigger('click');
    expect(galleryClick).toHaveBeenCalledOnce();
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
