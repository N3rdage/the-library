import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { reactive } from 'vue';
import AddBookAssistantSheet from './AddBookAssistantSheet.vue';
import { newSession, type AssistantSession, type ProposedCrop } from './addBookAssistant';
import { cropToJpeg } from '../photos/cropJpeg';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(new Blob(['cropped']))) }));

enableAutoUnmount(afterEach);

const InlineSheet = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const crop: ProposedCrop = { photo: 1, x: 0.1, y: 0.2, w: 0.5, h: 0.6, quarterTurns: 3 };

let created = 0;
let revoked: string[] = [];

// jsdom has no ResizeObserver, which the sheet's textarea reads.
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterAll(() => vi.unstubAllGlobals());

beforeEach(() => {
  created = 0;
  revoked = [];
  vi.mocked(cropToJpeg).mockClear();
  URL.createObjectURL = () => `blob:preview-${++created}`;
  URL.revokeObjectURL = (url: string) => void revoked.push(url);
});

function open(photos: Blob[], offered: ProposedCrop | null = crop) {
  const session = reactive<AssistantSession>({ ...newSession(), photos, crop: offered });
  const sheet = mount(AddBookAssistantSheet, {
    props: { session, photoCount: photos.length, modelValue: true },
    global: { plugins: [createBookcaseVuetify()], stubs: { VBottomSheet: InlineSheet } },
  });
  return { session, sheet };
}

describe('the crop offer in the sheet', () => {
  it('shows the preview with Yes, No and Adjust by hand, and hands the photo, box and turns over', async () => {
    const photo = new Blob(['photo']);
    const { sheet } = open([photo]);
    await flushPromises();

    expect(sheet.get('[data-test="assistant-crop"] img').attributes('src')).toBe('blob:preview-1');
    expect(sheet.text()).toContain('This crop of photo 1 as the cover photo?');
    expect(sheet.find('[data-test="assistant-crop-yes"]').exists()).toBe(true);
    expect(sheet.find('[data-test="assistant-crop-no"]').exists()).toBe(true);

    await sheet.get('[data-test="assistant-crop-adjust"]').trigger('click');

    expect(sheet.emitted('adjustCrop')).toEqual([[photo, { x: 0.1, y: 0.2, w: 0.5, h: 0.6 }, 3]]);
  });

  it('says so, with only No, when the photo is no longer here', async () => {
    const { sheet } = open([]);
    await flushPromises();

    expect(sheet.get('[data-test="assistant-waiting"]').text()).toContain('Waiting for you');
    expect(sheet.get('[data-test="assistant-crop-gone"]').text()).toContain('Photo 1 is no longer here');
    expect(sheet.find('[data-test="assistant-crop-adjust"]').exists()).toBe(false);
    expect(sheet.find('[data-test="assistant-crop-yes"]').exists()).toBe(false);
    expect(sheet.find('[data-test="assistant-crop-no"]').exists()).toBe(true);
    expect(cropToJpeg).not.toHaveBeenCalled();
  });

  it('offers Adjust by hand and No when the crop could not be made', async () => {
    vi.mocked(cropToJpeg).mockRejectedValueOnce(new Error('bad'));
    const { sheet } = open([new Blob(['photo'])]);
    await flushPromises();

    expect(sheet.get('[data-test="assistant-crop-failed"]').text()).toBe('This crop could not be made.');
    expect(sheet.find('[data-test="assistant-crop-adjust"]').exists()).toBe(true);
    expect(sheet.find('[data-test="assistant-crop-no"]').exists()).toBe(true);
    expect(sheet.find('[data-test="assistant-crop-yes"]').exists()).toBe(false);
  });

  it('says the preview is being made until it is ready', async () => {
    let finish: (blob: Blob) => void = () => undefined;
    vi.mocked(cropToJpeg).mockReturnValueOnce(new Promise<Blob>((resolve) => (finish = resolve)));
    const { sheet } = open([new Blob(['photo'])]);
    await flushPromises();

    expect(sheet.get('[data-test="assistant-crop-making"]').text()).toBe('Making the preview…');

    finish(new Blob(['cropped']));
    await flushPromises();
    expect(sheet.find('[data-test="assistant-crop-making"]').exists()).toBe(false);
    expect(sheet.find('[data-test="assistant-crop"] img').exists()).toBe(true);
  });

  it('replaces the preview with a newer crop, and lets go of the old one', async () => {
    const { session, sheet } = open([new Blob(['one']), new Blob(['two'])]);
    await flushPromises();

    session.crop = { ...crop, photo: 2 };
    await flushPromises();

    expect(revoked).toEqual(['blob:preview-1']);
    expect(sheet.get('[data-test="assistant-crop"] img').attributes('src')).toBe('blob:preview-2');
    expect(sheet.text()).toContain('This crop of photo 2');
  });
});
