import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import EditionCoverDialog from './EditionCoverDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';

vi.mock('../photos/resizeJpeg', () => ({
  resizeToJpeg: vi.fn((file: Blob) => (file.size === 0 ? Promise.reject(new Error('bad')) : Promise.resolve(file))),
}));

vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(new Blob(['cropped photo']))) }));

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

let revoked: string[] = [];

beforeEach(() => {
  revoked = [];
  URL.createObjectURL = () => 'blob:cover';
  URL.revokeObjectURL = (url: string) => void revoked.push(url);
});

function open(post: ReturnType<typeof vi.fn>) {
  return mount(EditionCoverDialog, {
    props: { editionId: 5, modelValue: true, client: { POST: post, GET: vi.fn() } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
}

async function choose(page: ReturnType<typeof open>, file: File, crop: 'use' | 'cancel' = 'use') {
  const field = page.get('[data-test="cover-file"]');
  Object.defineProperty(field.element, 'files', { value: [file], configurable: true });
  await field.trigger('change');
  await flushPromises();
  if (file.size === 0) return;
  await page.get(`[data-test="crop-${crop}"]`).trigger('click');
  await flushPromises();
}

const photo = () => new File(['jpeg'], 'cover.jpg', { type: 'image/jpeg' });

describe('EditionCoverDialog', () => {
  it('offers to take a photo or choose an image, and cannot upload before one is chosen', () => {
    const page = open(vi.fn());

    expect(page.get('[data-test="cover-file-take"]').text()).toBe('Take a photo');
    expect(page.get('[data-test="cover-file-choose"]').text()).toBe('Choose an image');
    expect(page.get('[data-test="cover-upload"]').attributes('disabled')).toBeDefined();
  });

  it('previews an image chosen from the device', async () => {
    const page = open(vi.fn());

    const field = page.get('[data-test="cover-file-gallery"]');
    Object.defineProperty(field.element, 'files', { value: [photo()], configurable: true });
    await field.trigger('change');
    await flushPromises();
    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="cover-preview"]').exists()).toBe(true);
    expect(page.get('[data-test="cover-file-choose"]').text()).toBe('Choose a different image');
  });

  it('crops and previews a photo taken with the in-page camera', async () => {
    const page = open(vi.fn());

    page.getComponent(PhotoSourceButtons).vm.$emit('captured', new Blob(['shot']));
    await flushPromises();
    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="cover-preview"]').exists()).toBe(true);
    expect(page.get('[data-test="cover-upload"]').attributes('disabled')).toBeUndefined();
  });

  it('previews the chosen photo and enables Upload', async () => {
    const page = open(vi.fn());

    await choose(page, photo());

    expect(page.find('[data-test="cover-preview"]').exists()).toBe(true);
    expect(page.get('[data-test="cover-upload"]').attributes('disabled')).toBeUndefined();
  });

  it('keeps nothing when the crop is cancelled', async () => {
    const page = open(vi.fn());

    await choose(page, photo(), 'cancel');

    expect(page.find('[data-test="cover-preview"]').exists()).toBe(false);
    expect(page.get('[data-test="cover-upload"]').attributes('disabled')).toBeDefined();
  });

  it('uploads to the edition, then closes and says so', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { coverUrl: 'https://covers.example/x.jpg' }));
    const page = open(post);
    await choose(page, photo());

    await page.get('[data-test="cover-upload"]').trigger('click');
    await flushPromises();

    expect(post.mock.calls[0]?.[0]).toBe('/api/editions/{editionId}/cover');
    expect(post.mock.calls[0]?.[1]).toMatchObject({ params: { path: { editionId: 5 } } });
    expect(page.emitted('uploaded')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('keeps the dialog open and shows the server problem when the upload is refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(502, { detail: 'Upload failed. Try again or check the file.' }));
    const page = open(post);
    await choose(page, photo());

    await page.get('[data-test="cover-upload"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="cover-error"]').text()).toBe('Could not upload the photo (Upload failed. Try again or check the file).');
    expect(page.emitted('uploaded')).toBeUndefined();
    expect(page.get('[data-test="cover-upload"]').attributes('disabled')).toBeUndefined();
  });

  it('asks for a connection check when there is no signal', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('offline'));
    const page = open(post);
    await choose(page, photo());

    await page.get('[data-test="cover-upload"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="cover-error"]').text()).toBe('Could not upload the photo. Check your connection and try again.');
    expect(page.emitted('uploaded')).toBeUndefined();
  });

  it('says so when the photo cannot be prepared', async () => {
    const page = open(vi.fn());

    await choose(page, new File([], 'empty.jpg'));

    expect(page.get('[data-test="cover-error"]').text()).toBe('That photo could not be prepared. Try another one.');
    expect(page.find('[data-test="cover-preview"]').exists()).toBe(false);
  });

  it('closes on Cancel without uploading, and lets go of the preview when unmounted', async () => {
    const post = vi.fn();
    const page = open(post);
    await choose(page, photo());

    await page.get('[data-test="cover-cancel"]').trigger('click');
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
    page.unmount();

    expect(post).not.toHaveBeenCalled();
    // One for the crop dialog's copy of the photo and one for the preview.
    expect(revoked).toEqual(['blob:cover', 'blob:cover']);
  });
});
