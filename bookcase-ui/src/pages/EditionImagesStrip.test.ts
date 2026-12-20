import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import EditionImagesStrip from './EditionImagesStrip.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));

vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(new Blob(['cropped photo']))) }));

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

beforeEach(() => {
  URL.createObjectURL = () => 'blob:image';
  URL.revokeObjectURL = () => undefined;
});

function image(id: number, sortOrder: number, extra: Record<string, unknown> = {}) {
  return { id, kind: 'Front', caption: null, copyId: null, url: `https://img.example/${id}.jpg`, sortOrder, ...extra };
}

const copies = [{ value: 31, title: 'Copy 1' }, { value: 32, title: 'Copy 2 (signed)' }];

function mountStrip(images: unknown[], overrides: Record<string, ReturnType<typeof vi.fn>> = {}) {
  const client = {
    POST: vi.fn().mockResolvedValue(answer(201, { imageId: 9, url: 'u' })),
    PUT: vi.fn().mockResolvedValue(answer(204)),
    DELETE: vi.fn().mockResolvedValue(answer(204)),
    ...overrides,
  };
  const page = mount(EditionImagesStrip, {
    props: { editionId: 5, images: images as never, copies, client: client as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, client };
}

async function addPhoto(page: ReturnType<typeof mount>) {
  await page.get('[data-test="add-image"]').trigger('click');
  const field = page.get('[data-test="image-file-gallery"]');
  Object.defineProperty(field.element, 'files', { value: [new File(['jpeg'], 'p.jpg', { type: 'image/jpeg' })], configurable: true });
  await field.trigger('change');
  await flushPromises();
  await page.get('[data-test="crop-use"]').trigger('click');
  await flushPromises();
}

describe('EditionImagesStrip', () => {
  it('shows the thumbnails in sort order with the count', () => {
    const { page } = mountStrip([image(2, 2, { kind: 'Back' }), image(1, 1), image(3, 3, { kind: 'TitlePage' })]);

    const urls = page.findAll('[data-test="image-thumb"] img').map((img) => img.attributes('src'));
    expect(urls).toEqual(['https://img.example/1.jpg', 'https://img.example/2.jpg', 'https://img.example/3.jpg']);
    expect(page.findAll('[data-test="image-item"]').map((item) => item.text())).toEqual(['Front', 'Back', 'Title page']);
    expect(page.get('[data-test="image-count"]').text()).toBe('Images: 3 of 12');
    expect(page.get('[data-test="add-image"]').attributes('disabled')).toBeUndefined();
    expect(page.find('[data-test="image-limit"]').exists()).toBe(false);
  });

  it('shows nothing to scroll and no Manage button when there are no images', () => {
    const { page } = mountStrip([]);

    expect(page.find('[data-test="image-strip"]').exists()).toBe(false);
    expect(page.find('[data-test="manage-images"]').exists()).toBe(false);
    expect(page.get('[data-test="image-count"]').text()).toBe('Images: 0 of 12');
  });

  it('disables Add image at the limit and says why', () => {
    const { page } = mountStrip(Array.from({ length: 12 }, (_, index) => image(index + 1, index + 1)));

    expect(page.get('[data-test="image-count"]').text()).toBe('Images: 12 of 12');
    expect(page.get('[data-test="add-image"]').attributes('disabled')).toBeDefined();
    expect(page.get('[data-test="image-limit"]').text()).toContain('at most 12 images');
  });

  it('opens the viewer at the tapped image, with its kind, copy and caption', async () => {
    const { page } = mountStrip([image(1, 1), image(2, 2, { kind: 'Inscription', caption: 'To Ann, 1962', copyId: 32 })]);
    expect(page.find('[data-test="image-viewer"]').exists()).toBe(false);

    await page.findAll('[data-test="image-thumb"]')[1]!.trigger('click');

    const viewer = page.get('[data-test="image-viewer"]');
    expect(viewer.text()).toContain('Image 2 of 2');
    expect(viewer.text()).toContain('Inscription');
    expect(viewer.text()).toContain('Copy 2 (signed)');
    expect(viewer.text()).toContain('To Ann, 1962');
  });

  it('adds an image with its kind, caption and copy', async () => {
    const { page, client } = mountStrip([]);
    await addPhoto(page);
    expect(page.find('[data-test="image-preview"]').exists()).toBe(true);

    await page.get('[data-test="image-caption"] input').setValue('  Water stain  ');
    await page.getComponent('[data-test="image-kind"]').setValue('Plate');
    await page.getComponent('[data-test="image-copy"]').setValue(32);
    await page.get('[data-test="image-save"]').trigger('click');
    await flushPromises();

    expect(client.POST).toHaveBeenCalledOnce();
    const [path, init] = client.POST.mock.calls[0]!;
    expect(path).toBe('/api/editions/{editionId}/images');
    expect(init.params).toEqual({ path: { editionId: 5 } });
    const form = init.bodySerializer() as FormData;
    expect(form.get('kind')).toBe('Plate');
    expect(form.get('caption')).toBe('Water stain');
    expect(form.get('copyId')).toBe('32');
    expect(form.get('image')).toBeInstanceOf(Blob);
    expect(page.emitted('changed')).toHaveLength(1);
    expect(page.find('[data-test="edition-image-dialog"]').exists()).toBe(false);
  });

  it('cannot add before a photo is chosen, and refuses a caption over 200 characters', async () => {
    const { page, client } = mountStrip([]);
    await page.get('[data-test="add-image"]').trigger('click');
    expect(page.get('[data-test="image-save"]').attributes('disabled')).toBeDefined();

    await addPhoto(page);
    await page.get('[data-test="image-caption"] input').setValue('x'.repeat(201));

    expect(page.get('[data-test="edition-image-dialog"]').text()).toContain('At most 200 characters.');
    expect(page.get('[data-test="edition-image-dialog"]').text()).toContain('201 / 200');
    expect(page.get('[data-test="image-save"]').attributes('disabled')).toBeDefined();
    expect(client.POST).not.toHaveBeenCalled();
  });

  it('shows the server problem in the dialog and keeps it open when an add is refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'An edition holds at most 12 images.' }));
    const { page } = mountStrip([], { POST: post });
    await addPhoto(page);

    await page.get('[data-test="image-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="image-error"]').text()).toBe('Could not add the image (An edition holds at most 12 images).');
    expect(page.emitted('changed')).toBeUndefined();
  });

  it('asks for a connection check when there is no signal', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('offline'));
    const { page } = mountStrip([], { POST: post });
    await addPhoto(page);

    await page.get('[data-test="image-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="image-error"]').text()).toBe('Could not add the image. Check your connection and try again.');
  });

  it('relabels an image with the new kind, caption and copy', async () => {
    const { page, client } = mountStrip([image(7, 1, { caption: 'Old', copyId: 31 })]);
    await page.get('[data-test="manage-images"]').trigger('click');

    await page.get('[data-test="image-edit"]').trigger('click');
    const dialog = page.get('[data-test="edition-image-dialog"]');
    expect(dialog.text()).toContain('Edit image');
    expect(dialog.find('[data-test="image-file-take"]').exists()).toBe(false);
    expect((page.get('[data-test="image-caption"] input').element as HTMLInputElement).value).toBe('Old');

    await page.get('[data-test="image-caption"] input').setValue('');
    await page.getComponent('[data-test="image-kind"]').setValue('Spine');
    await page.getComponent('[data-test="image-copy"]').setValue(null);
    await page.get('[data-test="image-save"]').trigger('click');
    await flushPromises();

    expect(client.PUT).toHaveBeenCalledWith('/api/editions/{editionId}/images/{imageId}', {
      params: { path: { editionId: 5, imageId: 7 } },
      body: { kind: 'Spine', caption: null, copyId: null },
    });
    expect(page.emitted('changed')).toHaveLength(1);
  });

  it('asks before removing, then deletes the image', async () => {
    const { page, client } = mountStrip([image(7, 1), image(8, 2)]);
    await page.get('[data-test="manage-images"]').trigger('click');

    await page.findAll('[data-test="image-remove"]')[1]!.trigger('click');
    expect(page.get('[data-test="remove-image-dialog"]').text()).toContain('Remove this image?');
    expect(client.DELETE).not.toHaveBeenCalled();

    await page.get('[data-test="remove-image-confirm"]').trigger('click');
    await flushPromises();

    expect(client.DELETE).toHaveBeenCalledWith('/api/editions/{editionId}/images/{imageId}', { params: { path: { editionId: 5, imageId: 8 } } });
    expect(page.emitted('changed')).toHaveLength(1);
    expect(page.find('[data-test="remove-image-dialog"]').exists()).toBe(false);
  });

  it('keeps the image when the remove confirmation is cancelled', async () => {
    const { page, client } = mountStrip([image(7, 1)]);
    await page.get('[data-test="manage-images"]').trigger('click');
    await page.get('[data-test="image-remove"]').trigger('click');

    await page.get('[data-test="remove-image-cancel"]').trigger('click');

    expect(client.DELETE).not.toHaveBeenCalled();
    expect(page.find('[data-test="remove-image-dialog"]').exists()).toBe(false);
  });

  it('moves an image along by sending the whole new order', async () => {
    const { page, client } = mountStrip([image(1, 1), image(2, 2), image(3, 3)]);
    await page.get('[data-test="manage-images"]').trigger('click');
    const lefts = page.findAll('[data-test="image-left"]');
    const rights = page.findAll('[data-test="image-right"]');
    expect(lefts[0]!.attributes('disabled')).toBeDefined();
    expect(rights[2]!.attributes('disabled')).toBeDefined();

    await rights[0]!.trigger('click');
    await flushPromises();
    await lefts[2]!.trigger('click');
    await flushPromises();

    expect(client.PUT).toHaveBeenNthCalledWith(1, '/api/editions/{editionId}/image-order', { params: { path: { editionId: 5 } }, body: { imageIds: [2, 1, 3] } });
    expect(client.PUT).toHaveBeenNthCalledWith(2, '/api/editions/{editionId}/image-order', { params: { path: { editionId: 5 } }, body: { imageIds: [1, 3, 2] } });
    expect(page.emitted('changed')).toHaveLength(2);
  });

  it('keeps the move buttons disabled while the parent reloads', async () => {
    const { page } = mountStrip([image(1, 1), image(2, 2), image(3, 3)]);
    await page.get('[data-test="manage-images"]').trigger('click');
    const moves = () => page.findAll('[data-test="image-left"], [data-test="image-right"]');
    expect(moves().some((button) => button.attributes('disabled') === undefined)).toBe(true);

    await page.setProps({ reloading: true });
    expect(moves().every((button) => button.attributes('disabled') !== undefined)).toBe(true);

    await page.setProps({ reloading: false });
    expect(page.findAll('[data-test="image-right"]')[0]!.attributes('disabled')).toBeUndefined();
  });

  it('shows the refusal when a move is refused', async () => {
    const put = vi.fn().mockResolvedValue(answer(409, { detail: 'The order must name every image.' }));
    const { page } = mountStrip([image(1, 1), image(2, 2)], { PUT: put });
    await page.get('[data-test="manage-images"]').trigger('click');

    await page.get('[data-test="image-right"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="images-error"]').text()).toBe('Could not move the image (The order must name every image).');
    expect(page.emitted('changed')).toBeUndefined();
  });

  it('shows the refusal when a remove is refused', async () => {
    const del = vi.fn().mockResolvedValue(answer(404, { detail: 'No such image.' }));
    const { page } = mountStrip([image(1, 1)], { DELETE: del });
    await page.get('[data-test="manage-images"]').trigger('click');
    await page.get('[data-test="image-remove"]').trigger('click');

    await page.get('[data-test="remove-image-confirm"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="images-error"]').text()).toBe('Could not remove the image (No such image).');
  });

  it('uses an image as the cover from the manage buttons, then asks for a refresh', async () => {
    const { page, client } = mountStrip([image(7, 1), image(8, 2)]);
    await page.get('[data-test="manage-images"]').trigger('click');

    await page.findAll('[data-test="image-use-as-cover"]')[1]!.trigger('click');
    await flushPromises();

    expect(client.POST).toHaveBeenCalledWith('/api/editions/{editionId}/images/{imageId}/cover', { params: { path: { editionId: 5, imageId: 8 } } });
    expect(page.emitted('changed')).toHaveLength(1);
  });

  it('uses the viewed image as the cover from the viewer', async () => {
    const { page, client } = mountStrip([image(7, 1), image(8, 2)]);
    await page.findAll('[data-test="image-thumb"]')[1]!.trigger('click');

    await page.get('[data-test="viewer-use-as-cover"]').trigger('click');
    await flushPromises();

    expect(client.POST).toHaveBeenCalledWith('/api/editions/{editionId}/images/{imageId}/cover', { params: { path: { editionId: 5, imageId: 8 } } });
    expect(page.emitted('changed')).toHaveLength(1);
  });

  it('shows the refusal when using an image as the cover is refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(404, { detail: 'No such image.' }));
    const { page } = mountStrip([image(7, 1)], { POST: post });
    await page.get('[data-test="manage-images"]').trigger('click');

    await page.get('[data-test="image-use-as-cover"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="images-error"]').text()).toBe('Could not use the image as the cover (No such image).');
    expect(page.emitted('changed')).toBeUndefined();
  });
});
