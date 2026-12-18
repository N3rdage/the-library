import 'fake-indexeddb/auto';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { createMemoryHistory, createRouter } from 'vue-router';
import AddBookPage from './AddBookPage.vue';
import addBookPageSource from './AddBookPage.vue?raw';
import { assistantDraftKey } from './addBookAssistant';
import { deleteDB } from 'idb';
import { draftDatabaseName, loadDraft } from '../drafts/draftStore';
import { cropToJpeg } from '../photos/cropJpeg';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));
vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => new Response('cropped photo').blob()) }));

enableAutoUnmount(afterEach);

// jsdom has no visualViewport or ResizeObserver, which the sheet's overlay reads when it opens.
beforeAll(() => {
  vi.stubGlobal('visualViewport', Object.assign(new EventTarget(), { width: 800, height: 600, scale: 1 }));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterAll(() => vi.unstubAllGlobals());

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function fakeClient(providers: string[], turn: unknown) {
  const GET = vi.fn((path: string) =>
    Promise.resolve(path === '/api/ai/providers' ? answer(200, { providers, defaultProvider: null }) : answer(200, [])),
  );
  const POST = vi.fn(() => Promise.resolve(turn));
  return { GET, POST, client: { GET, POST } as never };
}

async function mountPage(client: never) {
  const router = createRouter({ history: createMemoryHistory(), routes: [] });
  const page = mount(AddBookPage, {
    props: { client },
    attachTo: document.body,
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return page;
}

describe('the Ask the assistant button', () => {
  it('is hidden when Anthropic is not an available provider', async () => {
    const page = await mountPage(fakeClient(['AzureOpenAI'], undefined).client);
    expect(page.find('[data-test="ask-assistant"]').exists()).toBe(false);
  });

  it('is hidden after the route answers 503', async () => {
    const page = await mountPage(fakeClient(['Anthropic'], answer(503, {})).client);
    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'hello';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
    await vi.waitFor(() => expect(page.find('[data-test="ask-assistant"]').exists()).toBe(false));
  });

  it('opens the sheet, keeps the conversation, and fills the form only on Use these', async () => {
    const turn = answer(200, {
      reply: 'Is it the Ace paperback?',
      changes: [{ field: 'title', value: 'Dune', source: { kind: 'asked' } }],
      conversation: 'token-1',
    });
    const page = await mountPage(fakeClient(['Anthropic'], turn).client);
    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'Dune';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();

    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-change"]')).not.toBeNull());
    expect(document.querySelector('[data-test="assistant-source"]')?.textContent).toContain('you said');
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
    await vi.waitFor(async () => expect((await loadDraft<{ conversation: string }>(assistantDraftKey))?.value.conversation).toBe('token-1'));

    (document.querySelector('[data-test="assistant-use"]') as HTMLElement).click();
    await flushPromises();
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect(page.get('[data-test="title"]').classes()).toContain('add__proposed');
    expect(page.get('[data-test="proposed-note"]').text()).toContain('filled in by the assistant');

    await page.get('[data-test="title"] input').setValue('Dune Messiah');
    expect(page.get('[data-test="title"]').classes()).not.toContain('add__proposed');
    expect(page.find('[data-test="proposed-note"]').exists()).toBe(false);
  });

  it('fills the category and genres on Use these, tints them, and saves them', async () => {
    const genres = [
      { id: 1, name: 'Reference', parentGenreId: null, parentName: null },
      { id: 2, name: 'Atlases', parentGenreId: 1, parentName: 'Reference' },
      { id: 3, name: 'Fantasy', parentGenreId: null, parentName: null },
    ];
    const turn = answer(200, {
      reply: 'It is an atlas.',
      changes: [
        { field: 'title', value: 'World Atlas', source: { kind: 'photo', photo: 1 } },
        { field: 'authors', value: 'Philip Atlas', source: { kind: 'photo', photo: 1 } },
        { field: 'category', value: 'NonFiction', source: { kind: 'photo', photo: 1 } },
        { field: 'genres', value: 'Reference; Atlases', source: { kind: 'photo', photo: 1 } },
        { field: 'editionNumber', value: '2', source: { kind: 'photo', photo: 1 } },
        { field: 'firstPublished', value: '1973', source: { kind: 'photo', photo: 1 } },
      ],
      conversation: 'token-1',
    });
    const GET = vi.fn((path: string) =>
      Promise.resolve(
        path === '/api/ai/providers'
          ? answer(200, { providers: ['Anthropic'], defaultProvider: null })
          : answer(200, path === '/api/genres/options' ? genres : []),
      ),
    );
    const POST = vi.fn((path: string) => Promise.resolve(path === '/api/books' ? answer(201, { bookId: 7 }) : turn));
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ name: 'book-detail', path: '/books/:id', component: { template: '<div />' } }],
    });
    const page = mount(AddBookPage, {
      props: { client: { GET, POST } as never },
      attachTo: document.body,
      global: { plugins: [router, createBookcaseVuetify()] },
    });
    await flushPromises();

    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'What is this?';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
    await vi.waitFor(() => expect(document.querySelectorAll('[data-test="assistant-change"]')).toHaveLength(6));
    const listed = [...document.querySelectorAll('[data-test="assistant-change"]')].map((li) => li.textContent);
    expect(listed.some((text) => text?.includes('Category') && text.includes('Non-Fiction'))).toBe(true);
    expect(listed.some((text) => text?.includes('Genres') && text.includes('Reference; Atlases'))).toBe(true);

    (document.querySelector('[data-test="assistant-use"]') as HTMLElement).click();
    await flushPromises();

    expect(page.get('[data-test="category"]').text()).toContain('Non-Fiction');
    expect(page.get('[data-test="category"]').classes()).toContain('add__proposed');
    expect(page.get('[data-test="genres"]').text()).toContain('Atlases');
    expect(page.findAll('[data-test="genres"] .v-chip')).toHaveLength(1);
    expect(page.get('[data-test="genres"]').classes()).toContain('add__proposed');
    expect((page.get('[data-test="editionNumber"] input').element as HTMLInputElement).value).toBe('2');
    expect(page.get('[data-test="editionNumber"]').classes()).toContain('add__proposed');
    expect((page.get('[data-test="firstPublished"] input').element as HTMLInputElement).value).toBe('1973');
    expect(page.get('[data-test="firstPublished"]').classes()).toContain('add__proposed');

    await page.get('form').trigger('submit');
    await vi.waitFor(() => expect(POST).toHaveBeenCalledWith('/api/books', expect.anything()));
    const body = (POST.mock.calls.find(([path]) => path === '/api/books') as unknown as [string, { body: unknown }])[1].body;
    expect(body).toMatchObject({ category: 'NonFiction', work: { genreIds: [2] } });
  });

  it('renders the reply\'s bold as a strong element, never as asterisks, and shows a format by its title', async () => {
    const turn = answer(200, {
      reply: 'I proposed **Hardcover** <b>x</b>.\n- one\n- **two**',
      changes: [{ field: 'format', value: 'TradePaperback', source: { kind: 'asked' } }],
      conversation: 'token-1',
    });
    const page = await mountPage(fakeClient(['Anthropic'], turn).client);
    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'Format?';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();

    await vi.waitFor(() => expect(document.querySelectorAll('[data-test="assistant-message"]').length).toBe(2));
    const message = document.querySelectorAll('[data-test="assistant-message"]')[1] as HTMLElement;
    expect([...message.querySelectorAll('strong')].map((strong) => strong.textContent)).toEqual(['Assistant:', 'Hardcover', 'two']);
    expect(message.textContent).not.toContain('**');
    expect(message.textContent).toContain('<b>x</b>');
    expect(message.querySelector('b')).toBeNull();
    expect(message.querySelectorAll('li').length).toBe(2);
    expect(document.querySelector('[data-test="assistant-change"]')?.textContent).toContain('Trade Paperback');
  });

  describe('waiting proposals', () => {
    beforeEach(() => deleteDB(draftDatabaseName));
    afterEach(() => deleteDB(draftDatabaseName));

    const turn = answer(200, {
      reply: 'Is it the Ace paperback?',
      changes: [
        { field: 'title', value: 'Dune', source: { kind: 'asked' } },
        { field: 'publisher', value: 'Ace', source: { kind: 'asked' } },
      ],
      conversation: 'token-1',
    });
    const titles = () => [...document.querySelectorAll('[data-test="assistant-change"]')].map((li) => li.textContent);

    async function proposed() {
      const page = await mountPage(fakeClient(['Anthropic'], turn).client);
      await page.get('[data-test="ask-assistant"]').trigger('click');
      await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"] textarea')).not.toBeNull());
      const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
      input.value = 'Dune';
      input.dispatchEvent(new Event('input'));
      await flushPromises();
      (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
      await vi.waitFor(() => expect(document.querySelectorAll('[data-test="assistant-change"]')).toHaveLength(2));
      return page;
    }

    const storedFields = async () =>
      (await loadDraft<{ proposals: { field: string }[] }>(assistantDraftKey))?.value.proposals.map((change) => change.field);

    it('dismisses one proposal, and keeps what is left with the draft', async () => {
      await proposed();
      expect(document.querySelector('[data-test="assistant-dismiss"]')?.getAttribute('aria-label')).toBe('Dismiss Title');

      (document.querySelector('[data-test="assistant-dismiss"]') as HTMLElement).click();
      await flushPromises();

      expect(titles()).toHaveLength(1);
      expect(titles()[0]).toContain('Publisher');
      expect(document.querySelector('[data-test="assistant-use"]')).not.toBeNull();
      await vi.waitFor(async () => expect(await storedFields()).toEqual(['publisher']));
    });

    it('dismisses all of them', async () => {
      await proposed();

      (document.querySelector('[data-test="assistant-dismiss-all"]') as HTMLElement).click();
      await flushPromises();

      expect(document.querySelector('[data-test="assistant-changes"]')).toBeNull();
      expect(document.querySelector('[data-test="assistant-use"]')).toBeNull();
      await vi.waitFor(async () => expect(await storedFields()).toEqual([]));
    });

    it('brings the waiting proposals back when the page is opened again', async () => {
      const first = await proposed();
      await vi.waitFor(async () => expect(await storedFields()).toEqual(['title', 'publisher']));
      first.unmount();

      const page = await mountPage(fakeClient(['Anthropic'], turn).client);
      await page.get('[data-test="ask-assistant"]').trigger('click');
      await vi.waitFor(() => expect(document.querySelectorAll('[data-test="assistant-change"]')).toHaveLength(2));
      expect(document.querySelector('[data-test="assistant-use"]')).not.toBeNull();
    });
  });

  describe('a cover and a crop offer', () => {
    // A yes saves the form's draft, which the next page would restore.
    afterEach(() => deleteDB(draftDatabaseName));

    const coverUrl = 'https://covers.openlibrary.org/b/id/1-M.jpg';
    const turn = answer(200, {
      reply: 'Here is a cover, and a crop of your photo.',
      changes: [],
      conversation: 'token-1',
      cover: { url: coverUrl, source: { kind: 'catalogue', url: coverUrl } },
      crop: { photo: 1, x: 0.1, y: 0.1, w: 0.8, h: 0.8, quarterTurns: 1 },
    });

    async function offered() {
      URL.createObjectURL = () => 'blob:offer';
      URL.revokeObjectURL = () => undefined;
      const fake = fakeClient(['Anthropic'], turn);
      const page = await mountPage(fake.client);
      await page.get('[data-test="ask-assistant"]').trigger('click');
      await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-photos"]')).not.toBeNull());
      const photos = document.querySelector('[data-test="assistant-photos"]') as HTMLInputElement;
      Object.defineProperty(photos, 'files', { value: [new File(['jpeg'], 'front.jpg')], configurable: true });
      photos.dispatchEvent(new Event('change'));
      await flushPromises();
      const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
      input.value = 'Find a cover';
      input.dispatchEvent(new Event('input'));
      await flushPromises();
      (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
      await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-crop"]')).not.toBeNull());
      return { page, fake };
    }

    it('shows the cover with its site, and a yes makes it the found cover', async () => {
      const { page } = await offered();
      expect(document.querySelector('[data-test="assistant-cover"] img')?.getAttribute('src')).toBe(coverUrl);
      expect(document.querySelector('[data-test="assistant-cover-host"]')?.textContent).toBe('covers.openlibrary.org');
      expect(page.find('[data-test="found-cover"]').exists()).toBe(false);

      (document.querySelector('[data-test="assistant-cover-yes"]') as HTMLElement).click();
      await flushPromises();

      expect(page.get('[data-test="found-cover"] img').attributes('src')).toBe(coverUrl);
      expect(document.querySelector('[data-test="assistant-cover"]')).toBeNull();
    });

    it('crops the conversation photo, and a yes makes it the cover photo', async () => {
      const { page } = await offered();
      expect(cropToJpeg).toHaveBeenLastCalledWith(expect.any(Blob), { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, 1);
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(false);

      (document.querySelector('[data-test="assistant-crop-yes"]') as HTMLElement).click();
      await flushPromises();

      expect(page.find('[data-test="remove-cover"]').exists()).toBe(true);
      expect(document.querySelector('[data-test="assistant-crop"]')).toBeNull();
    });

    it('adjusts the crop by hand at the assistant box, and the result becomes the cover photo', async () => {
      const { page } = await offered();

      (document.querySelector('[data-test="assistant-crop-adjust"]') as HTMLElement).click();
      await vi.waitFor(() => expect(document.querySelector('[data-test="cover-crop-dialog"]')).not.toBeNull());
      const box = document.querySelector('[data-test="crop-box"]') as HTMLElement;
      expect(box.style.left).toBe('10%');
      expect(box.style.width).toBe('80%');
      expect(document.body.textContent).toContain('The crop is turned upright after.');
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(false);

      vi.mocked(cropToJpeg).mockClear();
      (document.querySelector('[data-test="crop-use"]') as HTMLElement).click();
      await flushPromises();

      expect(cropToJpeg).toHaveBeenCalledWith(expect.any(Blob), { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, 1, 0);
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(true);
      expect(document.querySelector('[data-test="assistant-crop"]')).toBeNull();
    });

    it('keeps the waiting crop when the hand adjustment is cancelled', async () => {
      const { page } = await offered();

      (document.querySelector('[data-test="assistant-crop-adjust"]') as HTMLElement).click();
      await vi.waitFor(() => expect(document.querySelector('[data-test="crop-cancel"]')).not.toBeNull());
      (document.querySelector('[data-test="crop-cancel"]') as HTMLElement).click();
      await flushPromises();

      expect(document.querySelector('[data-test="assistant-crop"]')).not.toBeNull();
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(false);
    });

    describe('a set offer', () => {
      const setTurn = answer(200, {
        reply: 'These look like a set.',
        changes: [],
        conversation: 'token-2',
        set: { seriesName: 'Minerva Library', first: 2, last: 7, source: { kind: 'photo', photo: 1 } },
      });

      async function setOffered() {
        const page = await mountPage(fakeClient(['Anthropic'], setTurn).client);
        await page.get('[data-test="ask-assistant"]').trigger('click');
        await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"] textarea')).not.toBeNull());
        const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
        input.value = 'Volumes 2 to 7?';
        input.dispatchEvent(new Event('input'));
        await flushPromises();
        (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
        await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-set"]')).not.toBeNull());
        return page;
      }

      it('shows the set with its source, and the button opens Add a set filled in', async () => {
        const page = await setOffered();
        expect(document.querySelector('[data-test="assistant-set-summary"]')?.textContent).toBe('Volumes 2 to 7 of Minerva Library');
        expect(document.querySelector('[data-test="assistant-set-source"]')?.textContent).toBe('photo 1');
        const router = page.vm.$router;
        const push = vi.spyOn(router, 'push');

        (document.querySelector('[data-test="assistant-set-open"]') as HTMLElement).click();
        await flushPromises();

        expect(push).toHaveBeenCalledWith({ path: '/series/add-set', query: { seriesName: 'Minerva Library', range: '2-7' } });
      });

      it('drops the set on no', async () => {
        const page = await setOffered();
        const push = vi.spyOn(page.vm.$router, 'push');

        (document.querySelector('[data-test="assistant-set-no"]') as HTMLElement).click();
        await flushPromises();

        expect(document.querySelector('[data-test="assistant-set"]')).toBeNull();
        expect(push).not.toHaveBeenCalled();
      });
    });

    it('drops an offer on no, leaving the form as it was', async () => {
      const { page } = await offered();

      (document.querySelector('[data-test="assistant-cover-no"]') as HTMLElement).click();
      (document.querySelector('[data-test="assistant-crop-no"]') as HTMLElement).click();
      await flushPromises();

      expect(document.querySelector('[data-test="assistant-cover"]')).toBeNull();
      expect(document.querySelector('[data-test="assistant-crop"]')).toBeNull();
      expect(page.find('[data-test="found-cover"]').exists()).toBe(false);
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(false);
    });
  });
});

// jsdom does no layout, so this cannot measure the header at 360 px. It guards the structure and the
// rules that keep it from overflowing: the title in a row of its own, the actions in a wrapping row,
// and a button whose label wraps rather than pushing past the viewport.
describe('the header on a phone', () => {
  it('puts the title in its own row and the actions in a separate row', async () => {
    const page = await mountPage(fakeClient(['Anthropic'], undefined).client);
    const heading = page.get('.add__heading');
    const tools = page.get('.add__tools');
    expect(heading.get('h1').text()).toBe('Add a book');
    expect(heading.find('[data-test="add-set-link"]').exists()).toBe(false);
    expect(tools.find('[data-test="add-set-link"]').exists()).toBe(true);
    expect(tools.find('[data-test="ask-assistant"]').exists()).toBe(true);
  });

  it('wraps the rows and lets a button label wrap', () => {
    const rule = (selector: string) => {
      const start = addBookPageSource.indexOf(`\n${selector} {`);
      expect(start, `no rule for ${selector}`).toBeGreaterThan(-1);
      return addBookPageSource.slice(start, addBookPageSource.indexOf('}', start));
    };
    expect(rule('.add__header')).toContain('flex-wrap: wrap');
    expect(rule('.add__heading')).toContain('flex: 1 0 100%');
    expect(rule('.add__tools')).toContain('flex-wrap: wrap');
    expect(rule('.add__tools :deep(.v-btn)')).toContain('max-width: 100%');
    // Vuetify sets nowrap on the label element, not on the button itself.
    expect(rule('.add__tools :deep(.v-btn__content)')).toContain('white-space: normal');
  });
});
