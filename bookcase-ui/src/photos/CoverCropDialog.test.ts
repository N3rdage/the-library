import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { VSlider } from 'vuetify/components';
import CoverCropDialog from './CoverCropDialog.vue';
import { cropToJpeg } from './cropJpeg';
import { flattenToJpeg } from './flattenJpeg';
import type { CropBox } from './cropBox';
import { createBookcaseVuetify } from '../theme/vuetify';

const croppedBlob = new Blob(['cropped photo']);

vi.mock('./cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(croppedBlob)) }));
vi.mock('./flattenJpeg', () => ({ flattenToJpeg: vi.fn(() => Promise.resolve(croppedBlob)) }));

enableAutoUnmount(afterEach);

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

let revoked: string[] = [];
let created = 0;

beforeEach(() => {
  revoked = [];
  created = 0;
  vi.mocked(cropToJpeg).mockClear();
  vi.mocked(flattenToJpeg).mockClear();
  URL.createObjectURL = () => `blob:crop-${++created}`;
  URL.revokeObjectURL = (url: string) => void revoked.push(url);
});

function open(source: Blob | null = new Blob(['photo']), initialBox?: CropBox) {
  const page = mount(CoverCropDialog, {
    props: { modelValue: true, source, initialBox },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    attachTo: document.body,
  });
  // A 200 by 100 image on screen, so a drag of 20 pixels across is a tenth of it.
  const image = page.get('[data-test="crop-image"]').element;
  image.getBoundingClientRect = () => ({ width: 200, height: 100, left: 0, top: 0, right: 200, bottom: 100, x: 0, y: 0, toJSON: () => ({}) });
  for (const key of ['crop-box', 'crop-handle']) {
    page.get(`[data-test="${key}"]`).element.setPointerCapture = vi.fn();
  }
  return page;
}

function pointer(type: string, clientX: number, clientY: number) {
  return Object.assign(new Event(type, { bubbles: true, cancelable: true }), { clientX, clientY, pointerId: 1 });
}

async function drag(page: ReturnType<typeof open>, key: string, dx: number, dy: number) {
  const target = page.get(`[data-test="${key}"]`).element;
  target.dispatchEvent(pointer('pointerdown', 100, 50));
  target.dispatchEvent(pointer('pointermove', 100 + dx, 50 + dy));
  target.dispatchEvent(pointer('pointerup', 100 + dx, 50 + dy));
  await flushPromises();
}

const style = (page: ReturnType<typeof open>) => page.get('[data-test="crop-box"]').attributes('style');

describe('CoverCropDialog', () => {
  it('starts with the box over the whole image', () => {
    const page = open();

    expect(style(page)).toContain('left: 0%');
    expect(style(page)).toContain('width: 100%');
    expect(style(page)).toContain('height: 100%');
  });

  it('emits the cropped photo for the box, then closes', async () => {
    const source = new Blob(['photo']);
    const page = open(source);
    await drag(page, 'crop-handle', -40, -20);

    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(cropToJpeg).toHaveBeenCalledWith(source, { x: 0, y: 0, w: expect.closeTo(0.8), h: expect.closeTo(0.8) }, 0, 0);
    expect(page.emitted('cropped')).toEqual([[croppedBlob]]);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('starts at a given box and crops with the given turns', async () => {
    const source = new Blob(['photo']);
    const page = mount(CoverCropDialog, {
      props: { modelValue: true, source, initialBox: { x: 0.1, y: 0.2, w: 0.5, h: 0.4 }, quarterTurns: 3 },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
      attachTo: document.body,
    });

    expect(style(page)).toContain('left: 10%');
    expect(style(page)).toContain('top: 20%');
    expect(style(page)).toContain('width: 50%');
    expect(style(page)).toContain('height: 40%');
    expect(page.text()).toContain('The crop is turned upright after.');

    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(cropToJpeg).toHaveBeenCalledWith(source, { x: 0.1, y: 0.2, w: 0.5, h: 0.4 }, 3, 0);
  });

  it('pulls a given box inside the image and above the minimum size', () => {
    const page = mount(CoverCropDialog, {
      props: { modelValue: true, source: new Blob(['photo']), initialBox: { x: 0.9, y: -1, w: 0.5, h: 0 } },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
      attachTo: document.body,
    });

    expect(style(page)).toContain('left: 50%');
    expect(style(page)).toContain('top: 0%');
    expect(style(page)).toContain('width: 50%');
    expect(style(page)).toContain('height: 10%');
    expect(page.text()).not.toContain('turned upright');
  });

  it('turns the photo with the straighten slider and crops with that angle', async () => {
    const source = new Blob(['photo']);
    const page = open(source);
    expect(page.get('[data-test="crop-straighten-value"]').text()).toBe('0°');

    page.getComponent(VSlider).vm.$emit('update:modelValue', 2.5);
    await flushPromises();

    expect(page.get('[data-test="crop-straighten-value"]').text()).toBe('2.5°');
    expect(page.get('[data-test="crop-image"]').attributes('style')).toContain('rotate(2.5deg)');

    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(cropToJpeg).toHaveBeenCalledWith(source, { x: 0, y: 0, w: 1, h: 1 }, 0, 2.5);
  });

  it('allows fifteen degrees either way in half degree steps', () => {
    const slider = open().getComponent(VSlider);

    expect(slider.props()).toMatchObject({ min: -15, max: 15, step: 0.5 });
  });

  it('resets the slider with Reset and when reopened', async () => {
    const page = open();
    page.getComponent(VSlider).vm.$emit('update:modelValue', -4);
    await flushPromises();

    await page.get('[data-test="crop-straighten-reset"]').trigger('click');
    expect(page.get('[data-test="crop-straighten-value"]').text()).toBe('0°');

    page.getComponent(VSlider).vm.$emit('update:modelValue', 7);
    await flushPromises();
    await page.setProps({ modelValue: false });
    await page.setProps({ modelValue: true });
    expect(page.get('[data-test="crop-straighten-value"]').text()).toBe('0°');
  });

  it('opens the assistant box unturned, and hides the slider in Four corners', async () => {
    const page = open(new Blob(['photo']), { x: 0.1, y: 0.2, w: 0.5, h: 0.4 });
    expect(page.get('[data-test="crop-image"]').attributes('style')).toContain('rotate(0deg)');

    await page.get('[data-test="crop-mode-corners"]').trigger('click');

    expect(page.findComponent(VSlider).exists()).toBe(false);
  });

  it('closes on Cancel and emits nothing', async () => {
    const page = open();

    await page.get('[data-test="crop-cancel"]').trigger('click');

    expect(page.emitted('cropped')).toBeUndefined();
    expect(cropToJpeg).not.toHaveBeenCalled();
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('moves the box by dragging it, and not out of the image', async () => {
    const page = open();
    await drag(page, 'crop-handle', -100, -50);
    expect(style(page)).toContain('width: 50%');

    await drag(page, 'crop-box', 20, 5);
    expect(style(page)).toContain('left: 10%');
    expect(style(page)).toContain('top: 5%');

    await drag(page, 'crop-box', 500, 500);
    expect(style(page)).toContain('left: 50%');
    expect(style(page)).toContain('top: 50%');
  });

  it('resizes the box from its corner down to a minimum', async () => {
    const page = open();

    await drag(page, 'crop-handle', -500, -500);

    expect(style(page)).toContain('width: 10%');
    expect(style(page)).toContain('height: 10%');
  });

  it('shows an error and stays open when the crop fails', async () => {
    vi.mocked(cropToJpeg).mockRejectedValueOnce(new Error('bad'));
    const page = open();

    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="crop-error"]').text()).toContain('could not be cropped');
    expect(page.emitted('cropped')).toBeUndefined();
    expect(page.emitted('update:modelValue')).toBeUndefined();
  });

  it('starts at the new given box when reopened on the same photo', async () => {
    const page = open(new Blob(['photo']), { x: 0.1, y: 0.1, w: 0.5, h: 0.5 });
    await drag(page, 'crop-box', 20, 10);
    expect(style(page)).toContain('left: 20%');

    await page.setProps({ modelValue: false });
    await page.setProps({ initialBox: { x: 0.3, y: 0.2, w: 0.4, h: 0.6 }, modelValue: true });

    expect(style(page)).toContain('left: 30%');
    expect(style(page)).toContain('top: 20%');
    expect(style(page)).toContain('width: 40%');
    expect(style(page)).toContain('height: 60%');
  });

  it('starts at the whole image again when reopened without a given box after a drag', async () => {
    const page = open();
    await drag(page, 'crop-handle', -100, -50);
    expect(style(page)).toContain('width: 50%');

    await page.setProps({ modelValue: false });
    await page.setProps({ modelValue: true });

    expect(style(page)).toContain('left: 0%');
    expect(style(page)).toContain('width: 100%');
    expect(style(page)).toContain('height: 100%');
  });

  describe('four corners', () => {
    const corner = (page: ReturnType<typeof open>, index: number) => page.get(`[data-corner="${index}"]`);

    async function toCorners(page: ReturnType<typeof open>) {
      await page.get('[data-test="crop-mode-corners"]').trigger('click');
      await flushPromises();
      for (const handle of page.findAll('[data-test="crop-corner"]')) handle.element.setPointerCapture = vi.fn();
    }

    it('opens in Rectangle mode with a toggle for the other', () => {
      const page = open();

      expect(page.find('[data-test="crop-mode-rect"]').exists()).toBe(true);
      expect(page.find('[data-test="crop-mode-corners"]').exists()).toBe(true);
      expect(page.find('[data-test="crop-box"]').exists()).toBe(true);
      expect(page.findAll('[data-test="crop-corner"]')).toHaveLength(0);
      expect(page.text()).toContain('Drag the box to move it');
    });

    it('shows four handles at the box corners instead of the box', async () => {
      const page = open(new Blob(['photo']), { x: 0.1, y: 0.2, w: 0.5, h: 0.4 });
      await toCorners(page);

      expect(page.find('[data-test="crop-box"]').exists()).toBe(false);
      expect(page.findAll('[data-test="crop-corner"]')).toHaveLength(4);
      expect(corner(page, 0).attributes('style')).toContain('left: 10%');
      expect(corner(page, 2).attributes('style')).toContain('left: 60%');
      expect(corner(page, 2).attributes('style')).toContain('top: 60%');
      expect(page.text()).toContain('Drag each corner onto a corner of the book.');
    });

    it('moves only the dragged corner', async () => {
      const page = open(new Blob(['photo']), { x: 0.2, y: 0.2, w: 0.6, h: 0.6 });
      await toCorners(page);

      await drag(page, 'crop-corner', 20, 10);

      expect(corner(page, 0).attributes('style')).toContain('left: 30%');
      expect(corner(page, 0).attributes('style')).toContain('top: 30%');
      expect(corner(page, 1).attributes('style')).toContain('left: 80%');
    });

    it('keeps a corner where it last was when the drag goes on past the opposite side', async () => {
      const page = open(new Blob(['photo']), { x: 0.2, y: 0.2, w: 0.6, h: 0.6 });
      await toCorners(page);
      const target = corner(page, 0).element;

      target.dispatchEvent(pointer('pointerdown', 100, 50));
      target.dispatchEvent(pointer('pointermove', 120, 60));
      target.dispatchEvent(pointer('pointermove', 260, 100));
      target.dispatchEvent(pointer('pointerup', 260, 100));
      await flushPromises();

      expect(corner(page, 0).attributes('style')).toContain('left: 30%');
      expect(corner(page, 0).attributes('style')).toContain('top: 30%');
    });

    it('flattens the corners when used, then closes', async () => {
      const source = new Blob(['photo']);
      const page = open(source);
      await toCorners(page);

      await page.get('[data-test="crop-use"]').trigger('click');
      await flushPromises();

      expect(flattenToJpeg).toHaveBeenCalledWith(source, [
        { x: 0, y: 0 },
        { x: 1, y: 0 },
        { x: 1, y: 1 },
        { x: 0, y: 1 },
      ], 0);
      expect(cropToJpeg).not.toHaveBeenCalled();
      expect(page.emitted('cropped')).toEqual([[croppedBlob]]);
      expect(page.emitted('update:modelValue')).toEqual([[false]]);
    });

    it('is back in Rectangle mode when reopened', async () => {
      const page = open();
      await toCorners(page);

      await page.setProps({ modelValue: false });
      await page.setProps({ modelValue: true });

      expect(page.find('[data-test="crop-box"]').exists()).toBe(true);
      expect(page.findAll('[data-test="crop-corner"]')).toHaveLength(0);
    });
  });

  it('starts over with the whole image for a new photo, and lets go of the old preview', async () => {
    const page = open();
    await drag(page, 'crop-handle', -100, -50);

    await page.setProps({ source: new Blob(['another']) });

    expect(style(page)).toContain('width: 100%');
    expect(revoked).toEqual(['blob:crop-1']);
    page.unmount();
    expect(revoked).toEqual(['blob:crop-1', 'blob:crop-2']);
  });
});
