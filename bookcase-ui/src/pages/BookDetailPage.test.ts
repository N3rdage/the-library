import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const book = {
  id: 9,
  title: 'Mort',
  category: 'Fiction',
  status: 'Read',
  rating: 4,
  notes: 'Lent twice.',
  coverUrl: 'https://covers.example/mort.jpg',
  dateAdded: '2026-01-02T00:00:00Z',
  works: [
    {
      id: 3,
      title: 'Mort',
      subtitle: 'A Discworld Novel',
      authorName: 'Terry Pratchett',
      leadAuthorId: 5,
      firstPublishedDisplay: '1987',
      genres: ['Fantasy'],
      synopsis: { text: 'Death takes an apprentice.', source: 'OpenLibrary' },
    },
  ],
  editions: [
    {
      id: 11,
      isbn: '9780552131063',
      format: 'MassMarketPaperback',
      formatDisplay: 'Mass market paperback',
      publisher: 'Corgi',
      datePrintedDisplay: 'Oct 1987',
      coverUrl: null,
      isUserSupplied: false,
      editionNumber: 2,
      copies: [
        { id: 21, condition: 'VeryGood', dateAcquired: null, notes: null, openLoan: { loanId: 31, borrowerName: 'Ada', lentOn: '2026-03-01', dueOn: '2099-04-01' }, disposition: 'Owned', removedOn: null, removalNote: null, label: 'Blue', isOwned: true },
        { id: 23, condition: 'Fair', dateAcquired: null, notes: null, openLoan: null, disposition: 'Donated', removedOn: '2026-05-06', removalNote: 'Given to the school fair', label: null, isOwned: false },
      ],
    },
  ],
  tags: [{ id: 1, name: 'discworld' }],
  series: { id: 4, name: 'Discworld', type: 'Series', orderLabel: '4' },
  synopsis: { text: 'Book-level words.', source: 'Manual' },
};

// Unmounting clears VImg's size-poll timer, which otherwise can fire after the
// test environment is torn down ("window is not defined").
enableAutoUnmount(afterEach);

// The library list is still in the classic app: the link out says it leaves.
function expectClassicLibraryLink(page: ReturnType<typeof mountPage>) {
  const link = page.get('[data-test="classic-library"]');
  expect(link.attributes()).toMatchObject({ href: '/books', 'aria-label': 'Library (classic, leaves this app)' });
  expect(link.text()).toBe('Library (classic)');
  expect(link.find('.v-icon').exists()).toBe(true);
}

function mountPage(get: ReturnType<typeof vi.fn>) {
  return mount(BookDetailPage, {
    props: { id: '9', client: { GET: get } as never },
    global: { plugins: [createBookcaseVuetify()] },
  });
}

describe('BookDetailPage', () => {
  it('shows the book, its works, editions, an open loan and a removed copy', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, book));
    const page = mountPage(get);
    expect(page.find('[data-test="loading"]').exists()).toBe(true);
    await flushPromises();

    expect(get).toHaveBeenCalledWith('/api/books/{bookId}', { params: { path: { bookId: 9 } } });
    expect(page.get('[data-test="title"]').text()).toBe('Mort');
    expect(page.get('[data-test="series"]').text()).toContain('Discworld (#4)');
    expect(page.get('[data-test="status"]').text()).toBe('Read');
    expect(page.get('[data-test="notes"]').text()).toContain('Lent twice.');
    expect(page.get('[data-test="tags"]').text()).toContain('discworld');
    expect(page.get('[data-test="book-synopsis"]').text()).toContain('Book-level words.');
    expect(page.get('[data-test="work"]').text()).toContain('First published: 1987');
    expect(page.get('[data-test="work-synopsis"]').text()).toContain('Source: Open Library');
    expect(page.get('[data-test="author-link"]').attributes()).toMatchObject({
      href: '/authors/5',
      'aria-label': 'Terry Pratchett (classic, leaves this app)',
    });
    expect(page.find('[data-test="author-link"] .v-icon').exists()).toBe(true);
    expectClassicLibraryLink(page);
    expect(page.get('[data-test="edition"]').text()).toContain('2nd ed.');
    expect(page.get('[data-test="edition"]').text()).toContain('9780552131063');
    expect(page.get('[data-test="copy"]').text()).toContain('Very Good');
    expect(page.get('[data-test="loan"]').text()).toContain('Lent to Ada since 1 Mar 2026');
    expect(page.get('[data-test="loan"]').text()).toContain('due 1 Apr 2099');
    const removed = page.get('[data-test="removed-copy"]').text();
    expect(removed).toContain('Removed: Donated · 6 May 2026');
    expect(removed).toContain('Given to the school fair');
    expect(page.findAll('[data-test="copy"]')).toHaveLength(1);
  });

  it('says so when there is no such book', async () => {
    const page = mountPage(vi.fn().mockResolvedValue(answer(404, { status: 404 })));
    await flushPromises();

    expect(page.get('[data-test="not-found"]').text()).toContain('No book with ID 9 exists.');
    expect(page.find('[data-test="title"]').exists()).toBe(false);
    expectClassicLibraryLink(page);
  });

  it('shows an error, and loads again on retry', async () => {
    const get = vi.fn().mockResolvedValueOnce(answer(500, {})).mockResolvedValueOnce(answer(200, book));
    const page = mountPage(get);
    await flushPromises();

    expect(page.get('[data-test="failed"]').text()).toContain('The server answered 500.');

    await page.get('[data-test="retry"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="title"]').text()).toBe('Mort');
  });

  it('shows an error when the server cannot be reached', async () => {
    const page = mountPage(vi.fn().mockRejectedValue(new TypeError('offline')));
    await flushPromises();

    expect(page.get('[data-test="failed"]').text()).toContain('Could not reach the server');
  });
});
