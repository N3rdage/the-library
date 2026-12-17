import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import EditionEditDialog from './EditionEditDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';

const croppedBlob = new Blob(['cropped photo']);

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));
vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(croppedBlob)) }));

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const form = {
  id: 5,
  bookId: 9,
  isbn: '9780552131063',
  format: 'Hardcover',
  publisher: 'Corgi',
  datePrinted: 'Oct 1987',
  coverUrl: 'https://covers.example.com/mort.jpg',
};

const match = {
  isbn: '9780552131063',
  title: 'Mort',
  subtitle: null,
  author: 'Terry Pratchett',
  publisher: 'Gollancz',
  genreCandidates: [],
  datePrinted: '1987-10-01',
  datePrintedPrecision: 'Month',
  coverUrl: 'https://covers.example.com/found.jpg',
  source: 'Open Library',
  format: 'MassMarketPaperback',
};

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

async function open(opts: {
  editionId?: number;
  lookup?: unknown;
  post?: ReturnType<typeof vi.fn>;
  put?: ReturnType<typeof vi.fn>;
} = {}) {
  const get = vi.fn((path: string) => Promise.resolve(
    path === '/api/publishers/options' ? answer(200, [{ id: 1, name: 'Corgi' }, { id: 2, name: 'Gollancz' }])
      : path === '/api/editions/{editionId}/edit-form' ? answer(200, form)
        : (opts.lookup ?? answer(200, { existing: null, match, seriesSuggestion: null, matchedGenreIds: [] }))));
  const post = opts.post ?? vi.fn().mockResolvedValue(answer(201, { editionId: 77 }));
  const put = opts.put ?? vi.fn().mockResolvedValue(answer(204, undefined));
  const page = mount(EditionEditDialog, {
    props: { bookId: 9, editionId: opts.editionId, modelValue: true, client: { GET: get, POST: post, PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return { page, get, post, put };
}

const input = (page: ReturnType<typeof mount>, key: string) => page.get(`[data-test="${key}"] input`);
const value = (page: ReturnType<typeof mount>, key: string) => (input(page, key).element as HTMLInputElement).value;

describe('EditionEditDialog add', () => {
  it('shows the lookup and the first copy condition, and does not load an edition', async () => {
    const { page, get } = await open();

    expect(page.text()).toContain('Add edition');
    expect(page.find('[data-test="edition-lookup"]').exists()).toBe(true);
    expect(page.find('[data-test="edition-condition"]').exists()).toBe(true);
    expect(get).not.toHaveBeenCalledWith('/api/editions/{editionId}/edit-form', expect.anything());
  });

  it('keeps Look up disabled until there is an ISBN', async () => {
    const { page, get } = await open();

    expect(page.get('[data-test="edition-lookup"]').attributes('disabled')).toBeDefined();
    await input(page, 'edition-isbn').setValue('9780552131063');
    expect(page.get('[data-test="edition-lookup"]').attributes('disabled')).toBeUndefined();
    expect(get).not.toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', expect.anything());
  });

  it('prefills only empty fields from the lookup and always takes the format', async () => {
    const { page, get } = await open();
    await input(page, 'edition-isbn').setValue('978-0-552-13106-3');
    await input(page, 'edition-date').setValue('1990');

    await page.get('[data-test="edition-lookup"]').trigger('click');
    await flushPromises();

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780552131063' } } });
    expect(value(page, 'edition-date')).toBe('1990');
    expect(value(page, 'edition-cover')).toBe('https://covers.example.com/found.jpg');
    expect(page.get('[data-test="edition-publisher"]').text()).toContain('Gollancz');
    expect(page.get('[data-test="edition-format"]').text()).toContain('Mass Market Paperback');
    expect(page.get('[data-test="lookup-message"]').text()).toBe('Prefilled from Open Library. Edit anything before saving.');
  });

  it('says so when the lookup finds nothing', async () => {
    const { page } = await open({ lookup: answer(200, { existing: null, match: null, seriesSuggestion: null, matchedGenreIds: [] }) });
    await input(page, 'edition-isbn').setValue('9780552131063');

    await page.get('[data-test="edition-lookup"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="lookup-message"]').text()).toBe('No match found for ISBN 9780552131063.');
  });

  it('posts the edition with its first copy and closes', async () => {
    const { page, post } = await open();
    await input(page, 'edition-isbn').setValue('9780552131063');
    await input(page, 'edition-date').setValue('Oct 1987');
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/editions', {
      params: { path: { bookId: 9 } },
      body: {
        isbn: '9780552131063',
        format: 'TradePaperback',
        publisher: null,
        datePrinted: 'Oct 1987',
        coverUrl: '',
        firstCopyCondition: 'Good',
      },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('keeps the dialog open and shows the server problem', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { datePrinted: ['Could not read that date.'] } }));
    const { page } = await open({ post });

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Could not read that date.');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('says beside Save what the server refused and moves to that field', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { datePrinted: ['Could not read that date.'] } }));
    const { page } = await open({ post });
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').attributes('role')).toBe('alert');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Date printed');
    expect(focus).toHaveBeenCalled();
    focus.mockRestore();
  });

  it('says beside the disabled Save why it is off', async () => {
    const { page } = await open();

    await input(page, 'edition-cover').setValue('http://127.0.0.1/x.jpg');

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Use an https:// address');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Cover image URL');
  });

  it('refuses a cover URL the server would refuse, until it is fixed', async () => {
    const { page, post } = await open();

    await input(page, 'edition-cover').setValue('http://127.0.0.1/x.jpg');
    await flushPromises();

    expect(page.get('[data-test="edition-cover"]').text()).toContain('Use an https:// address');
    expect(page.get('[data-test="edition-save"]').attributes('disabled')).toBeDefined();
    expect(post).not.toHaveBeenCalled();

    await input(page, 'edition-cover').setValue('https://covers.example.com/x.jpg');
    await flushPromises();
    expect(page.get('[data-test="edition-save"]').attributes('disabled')).toBeUndefined();
  });

  it('refuses a localhost cover URL', async () => {
    const { page } = await open();

    for (const url of ['https://localhost/x.jpg', 'https://covers.localhost/x.jpg']) {
      await input(page, 'edition-cover').setValue(url);
      await flushPromises();
      expect(page.get('[data-test="edition-cover"]').text()).toContain('Use an https:// address');
      expect(page.get('[data-test="edition-save"]').attributes('disabled')).toBeDefined();
    }
  });
});

async function choosePhoto(page: ReturnType<typeof mount>, crop = true) {
  const field = page.get('[data-test="edition-photo-file"]');
  Object.defineProperty(field.element, 'files', { value: [new File(['jpeg'], 'cover.jpg')], configurable: true });
  await field.trigger('change');
  await flushPromises();
  await page.get(crop ? '[data-test="crop-use"]' : '[data-test="crop-cancel"]').trigger('click');
  await flushPromises();
}

describe('EditionEditDialog cover photo', () => {
  beforeEach(() => {
    URL.createObjectURL = () => 'blob:crop';
    URL.revokeObjectURL = () => undefined;
  });

  it('crops a photo taken with the in-page camera', async () => {
    const { page } = await open({ post: vi.fn() });

    page.getComponent(PhotoSourceButtons).vm.$emit('captured', new Blob(['shot']));
    await flushPromises();
    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="edition-photo-remove"]').exists()).toBe(true);
  });

  it('keeps the cropped photo, and keeps nothing when the crop is cancelled', async () => {
    const post = vi.fn()
      .mockResolvedValueOnce(answer(201, { editionId: 77 }))
      .mockResolvedValueOnce(answer(200, { coverUrl: 'https://covers.example/x.jpg' }));
    const { page } = await open({ post });
    await choosePhoto(page, false);
    expect(page.find('[data-test="edition-photo-remove"]').exists()).toBe(false);

    await choosePhoto(page);
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    const serialise = (post.mock.calls[1]?.[1] as { bodySerializer: () => FormData }).bodySerializer;
    expect((serialise().get('cover') as File).size).toBe(croppedBlob.size);
  });

  it('offers to add a photo, then to change or remove it', async () => {
    const { page } = await open();
    expect(page.get('[data-test="edition-photo-file-take"]').text()).toBe('Take a cover photo');
    expect(page.get('[data-test="edition-photo-file-choose"]').text()).toBe('Choose a cover image');
    expect(page.find('[data-test="edition-photo-remove"]').exists()).toBe(false);

    await choosePhoto(page);
    expect(page.get('[data-test="edition-photo-file-take"]').text()).toBe('Take a new cover photo');
    expect(page.get('[data-test="edition-photo-file-choose"]').text()).toBe('Choose a different image');

    await page.get('[data-test="edition-photo-remove"]').trigger('click');
    expect(page.get('[data-test="edition-photo-file-take"]').text()).toBe('Take a cover photo');
  });

  it('uploads the photo for the new edition once it is saved', async () => {
    const post = vi.fn()
      .mockResolvedValueOnce(answer(201, { editionId: 77 }))
      .mockResolvedValueOnce(answer(200, { coverUrl: 'https://covers.example/x.jpg' }));
    const { page } = await open({ post });
    await choosePhoto(page);

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(post.mock.calls[1]?.[0]).toBe('/api/editions/{editionId}/cover');
    expect(post.mock.calls[1]?.[1]).toMatchObject({ params: { path: { editionId: 77 } } });
    expect(page.emitted('saved')).toEqual([[undefined]]);
  });

  it('uploads the photo for an edited edition after the put', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { coverUrl: 'https://covers.example/x.jpg' }));
    const { page, put } = await open({ editionId: 5, post });
    await choosePhoto(page);

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledTimes(1);
    expect(post.mock.calls[0]?.[0]).toBe('/api/editions/{editionId}/cover');
    expect(post.mock.calls[0]?.[1]).toMatchObject({ params: { path: { editionId: 5 } } });
  });

  it('uploads nothing when no photo was chosen', async () => {
    const { page, post } = await open();

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
  });

  it('keeps the edition saved and passes on a warning when the upload fails', async () => {
    const post = vi.fn()
      .mockResolvedValueOnce(answer(201, { editionId: 77 }))
      .mockResolvedValueOnce(answer(503, { detail: 'Cover storage is not configured.' }));
    const { page } = await open({ post });
    await choosePhoto(page);

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(page.emitted('saved')).toEqual([[
      'The edition was saved, but its cover photo was not uploaded (Cover storage is not configured). You can add it from the book later.',
    ]]);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('uploads nothing when the edition itself is refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { datePrinted: ['Could not read that date.'] } }));
    const { page } = await open({ post });
    await choosePhoto(page);

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
    expect(page.emitted('saved')).toBeUndefined();
  });
});

describe('EditionEditDialog edit', () => {
  it('loads the edition and has no lookup or first copy field', async () => {
    const { page, get } = await open({ editionId: 5 });

    expect(get).toHaveBeenCalledWith('/api/editions/{editionId}/edit-form', { params: { path: { editionId: 5 } } });
    expect(page.text()).toContain('Edit edition');
    expect(value(page, 'edition-isbn')).toBe('9780552131063');
    expect(value(page, 'edition-date')).toBe('Oct 1987');
    expect(page.get('[data-test="edition-format"]').text()).toContain('Hardcover');
    expect(page.get('[data-test="edition-publisher"]').text()).toContain('Corgi');
    expect(page.find('[data-test="edition-lookup"]').exists()).toBe(false);
    expect(page.find('[data-test="edition-condition"]').exists()).toBe(false);
  });

  it('puts the changes', async () => {
    const { page, put } = await open({ editionId: 5 });
    await input(page, 'edition-isbn').setValue('');
    await input(page, 'edition-date').setValue('1988');
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/editions/{editionId}', {
      params: { path: { editionId: 5 } },
      body: {
        isbn: null,
        format: 'Hardcover',
        publisher: 'Corgi',
        datePrinted: '1988',
        coverUrl: 'https://covers.example.com/mort.jpg',
      },
    });
    expect(page.emitted('saved')).toHaveLength(1);
  });

  it('leaves a stored cover URL saveable while it is unchanged', async () => {
    const stored = 'http://127.0.0.1:10000/devstoreaccount1/book-covers/5.jpg';
    const get = vi.fn((path: string) => Promise.resolve(
      path === '/api/editions/{editionId}/edit-form' ? answer(200, { ...form, coverUrl: stored }) : answer(200, [])));
    const page = mount(EditionEditDialog, {
      props: { bookId: 9, editionId: 5, modelValue: true, client: { GET: get } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="edition-cover"]').text()).not.toContain('Use an https:// address');
    expect(page.get('[data-test="edition-save"]').attributes('disabled')).toBeUndefined();
  });

  it('cannot save when the edition did not load', async () => {
    const get = vi.fn((path: string) => Promise.resolve(
      path === '/api/editions/{editionId}/edit-form' ? answer(404, {}) : answer(200, [])));
    const page = mount(EditionEditDialog, {
      props: { bookId: 9, editionId: 5, modelValue: true, client: { GET: get } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toBe('Edition not found.');
    expect(page.find('[data-test="go-to-field"]').exists()).toBe(false);
    expect(page.get('[data-test="edition-save"]').attributes('disabled')).toBeDefined();
  });
});
