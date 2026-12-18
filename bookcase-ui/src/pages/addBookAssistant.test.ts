import { describe, expect, it, vi } from 'vitest';
import { reactive } from 'vue';
import { cropToJpeg } from '../photos/cropJpeg';
import {
  applyProposals,
  coverHost,
  cropProposed,
  cropSource,
  draftFromForm,
  mergeProposals,
  newSession,
  proposalValue,
  replyBlocks,
  restoreSession,
  sendTurn,
  setLocation,
  setSummary,
  sourceDetail,
  sourceLabel,
  startOver,
  stillProposed,
  toStored,
  turnBody,
  waitingFromSession,
  type ProposedChange,
} from './addBookAssistant';
import { emptyForm } from './addBookRules';

const croppedBlob = new Blob(['cropped']);
vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(croppedBlob)) }));

type Post = (path: string, init: { bodySerializer: () => FormData }) => Promise<unknown>;

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function reply(conversation: string, changes: ProposedChange[] = []) {
  return answer(200, { reply: `Reply ${conversation}`, changes, conversation });
}

// The request bodies are read as each call is made, as the real client does.
function client(...answers: unknown[]) {
  const bodies: FormData[] = [];
  const POST = vi.fn<Post>((_path, init) => {
    bodies.push(init.bodySerializer());
    return Promise.resolve(answers.shift());
  });
  return { POST: POST as unknown as Parameters<typeof sendTurn>[0]['POST'], bodies, calls: POST.mock.calls };
}

const asked = (field: string, value: string): ProposedChange => ({ field, value, source: { kind: 'asked' } });

describe('replyBlocks', () => {
  it('makes bold spans, and leaves a stray ** as text', () => {
    expect(replyBlocks('Try **Hardcover** now, or **maybe')).toEqual([
      {
        kind: 'para',
        spans: [
          { text: 'Try ', bold: false },
          { text: 'Hardcover', bold: true },
          { text: ' now, or **maybe', bold: false },
        ],
      },
    ]);
  });

  it('groups "- ", "* " and bullet lines into one list', () => {
    expect(replyBlocks('Proposed:\n- **Title** Dune\n* Ace\n• 1965\nDone')).toEqual([
      { kind: 'para', spans: [{ text: 'Proposed:', bold: false }] },
      {
        kind: 'list',
        items: [
          [{ text: 'Title', bold: true }, { text: ' Dune', bold: false }],
          [{ text: 'Ace', bold: false }],
          [{ text: '1965', bold: false }],
        ],
      },
      { kind: 'para', spans: [{ text: 'Done', bold: false }] },
    ]);
  });

  it('drops heading markers and keeps HTML as literal text', () => {
    expect(replyBlocks('## Title\n<b>x</b>')).toEqual([
      { kind: 'para', spans: [{ text: 'Title', bold: false }] },
      { kind: 'para', spans: [{ text: '<b>x</b>', bold: false }] },
    ]);
  });
});

describe('waiting', () => {
  it('waitingFromSession lists the proposals and the open offers', () => {
    const session = newSession();
    expect(waitingFromSession(session)).toEqual({ fields: [], cover: false, crop: false, set: false });

    session.proposals = [asked('format', 'TradePaperback')];
    session.cover = { url: 'https://x.test/c.jpg', source: { kind: 'web' } };
    session.set = { seriesName: 'S', first: 1, last: 2, source: { kind: 'asked' } };
    expect(waitingFromSession(session)).toEqual({
      fields: [{ field: 'format', value: 'TradePaperback' }],
      cover: true,
      crop: false,
      set: true,
    });
  });

  it('turnBody carries it as JSON, and sendTurn sends the session\'s', async () => {
    const waiting = { fields: [{ field: 'title', value: 'Dune' }], cover: false, crop: true, set: false };
    expect(JSON.parse(turnBody('hi', {}, null, [], waiting).get('waiting') as string)).toEqual(waiting);

    const session = newSession();
    session.proposals = [asked('title', 'Dune')];
    const { POST, bodies } = client(reply('t1'));
    await sendTurn({ POST }, session, 'hi', {}, []);
    expect(JSON.parse(bodies[0]?.get('waiting') as string)).toEqual({
      fields: [{ field: 'title', value: 'Dune' }],
      cover: false,
      crop: false,
      set: false,
    });
  });

  it('proposalValue shows a format by its title and anything else as sent', () => {
    expect(proposalValue(asked('format', 'TradePaperback'))).toBe('Trade Paperback');
    expect(proposalValue(asked('format', 'Unknown'))).toBe('Unknown');
    expect(proposalValue(asked('publisher', 'Ace'))).toBe('Ace');
  });
});

describe('sendTurn', () => {
  it('appends the words and the reply, keeps the proposals and carries the token to the next turn', async () => {
    const session = newSession();
    const { POST, bodies } = client(reply('t1', [asked('title', 'Dune')]), reply('t2'));

    expect(await sendTurn({ POST }, session, ' Dune ', { title: 'Du' }, [new Blob(['a'])])).toBe(true);
    expect(session.messages).toEqual([{ role: 'you', text: 'Dune' }, { role: 'assistant', text: 'Reply t1' }]);
    expect(session.proposals).toEqual([asked('title', 'Dune')]);

    await sendTurn({ POST }, session, 'Paperback', { title: 'Dune!' }, []);
    expect(session.proposals).toEqual([asked('title', 'Dune')]);
    expect(session.messages).toHaveLength(4);

    const [first, second] = bodies as [FormData, FormData];
    expect(first.get('message')).toBe('Dune');
    expect(first.get('conversation')).toBeNull();
    expect(JSON.parse(first.get('draft') as string)).toEqual({ title: 'Du' });
    expect(first.getAll('photos')).toHaveLength(1);
    expect(second.get('conversation')).toBe('t1');
    expect(JSON.parse(second.get('draft') as string)).toEqual({ title: 'Dune!' });
  });

  it('sends nothing for blank or over-long words, or while another turn is out', async () => {
    const session = newSession();
    const { POST, calls } = client();
    expect(await sendTurn({ POST }, session, '   ', {}, [])).toBe(false);
    expect(await sendTurn({ POST }, session, 'x'.repeat(2001), {}, [])).toBe(false);
    session.sending = true;
    expect(await sendTurn({ POST }, session, 'hello', {}, [])).toBe(false);
    expect(calls).toHaveLength(0);
  });

  it('marks the assistant unavailable on a 503', async () => {
    const session = newSession();
    await sendTurn(client(answer(503, {})), session, 'hello', {}, []);
    expect(session.available).toBe(false);
    expect(session.sending).toBe(false);
  });

  it('asks to wait a minute on a 429 and keeps the words for a retry', async () => {
    const session = newSession();
    await sendTurn(client(answer(429)), session, 'hello', {}, []);
    expect(session.problem?.kind).toBe('rate');
    expect(session.problem?.text).toContain('Wait a minute');
    expect(session.unsent).toBe('hello');
    expect(session.messages).toEqual([]);
  });

  it('offers a new conversation when the token is refused, and clears everything on it', async () => {
    const session = newSession();
    const { POST } = client(reply('t1'), answer(400, { errors: { conversation: ['Start a new one.'] } }));
    await sendTurn({ POST }, session, 'one', {}, []);
    await sendTurn({ POST }, session, 'two', {}, []);
    expect(session.problem?.kind).toBe('expired');
    expect(session.unsent).toBeNull();

    startOver(session);
    expect(session).toEqual(newSession());
  });

  it('keeps the unavailable mark when a conversation starts over', () => {
    const session = newSession();
    session.available = false;
    startOver(session);
    expect(session.available).toBe(false);
  });

  it('shows the problem text of any other 400', async () => {
    const session = newSession();
    await sendTurn(client(answer(400, { errors: { message: ['Use at most 2000 characters.'] } })), session, 'hi', {}, []);
    expect(session.problem).toEqual({ kind: 'invalid', text: 'Use at most 2000 characters.' });
  });

  it('offers a retry on a 502 and on a lost signal, and a retry can succeed', async () => {
    const session = newSession();
    const failing = client(answer(502, {}));
    await sendTurn(failing, session, 'hi', {}, []);
    expect(session.problem?.kind).toBe('failed');
    expect(session.unsent).toBe('hi');

    const offline = { POST: vi.fn().mockRejectedValue(new TypeError('network')) } as unknown as Parameters<typeof sendTurn>[0];
    await sendTurn(offline, session, 'hi', {}, []);
    expect(session.problem?.kind).toBe('offline');
    expect(session.unsent).toBe('hi');

    await sendTurn(client(reply('t1')), session, session.unsent as string, {}, []);
    expect(session.problem).toBeNull();
    expect(session.messages[0]).toEqual({ role: 'you', text: 'hi' });
  });
});

describe('mergeProposals', () => {
  it('replaces a waiting field in place, appends new fields and lets the last in a reply win', () => {
    const waiting = [asked('title', 'Dune'), asked('publisher', 'Ace')];
    const merged = mergeProposals(waiting, [asked('isbn', '1'), asked('title', 'Dune Messiah'), asked('isbn', '2')]);
    expect(merged).toEqual([asked('title', 'Dune Messiah'), asked('publisher', 'Ace'), asked('isbn', '2')]);
    expect(waiting).toEqual([asked('title', 'Dune'), asked('publisher', 'Ace')]);
  });

  it('leaves the waiting ones alone when a turn proposes nothing', async () => {
    const session = newSession();
    const { POST } = client(reply('t1', [asked('title', 'Dune')]), reply('t2'), reply('t3', [asked('title', 'Dune!'), asked('notes', 'Signed')]));
    await sendTurn({ POST }, session, 'a', {}, []);
    await sendTurn({ POST }, session, 'b', {}, []);
    expect(session.proposals).toEqual([asked('title', 'Dune')]);
    await sendTurn({ POST }, session, 'c', {}, []);
    expect(session.proposals).toEqual([asked('title', 'Dune!'), asked('notes', 'Signed')]);
  });
});

describe('the conversation kept with the draft', () => {
  it('stores the words and the token, and restores them', async () => {
    const session = newSession();
    await sendTurn(client(reply('t1', [asked('title', 'Dune')])), session, 'hi', {}, []);
    const restored = newSession();
    restoreSession(restored, toStored(session));
    expect(restored.messages).toEqual(session.messages);
    expect(restored.conversation).toBe('t1');
    expect(restored.proposals).toEqual([asked('title', 'Dune')]);

    restoreSession(restored, undefined);
    expect(restored.messages).toEqual([]);
    expect(restored.conversation).toBeNull();
    expect(restored.proposals).toEqual([]);
  });

  it('stores the waiting proposals, cover and set as plain copies, and not the crop', () => {
    const session = reactive(newSession());
    session.messages.push({ role: 'you', text: 'hi' });
    session.proposals = [asked('title', 'Dune')];
    session.cover = { url: 'https://example.org/c.jpg', source: { kind: 'web', url: 'https://example.org/c.jpg' } };
    session.set = { seriesName: 'Minerva Library', first: 2, last: 7, source: { kind: 'photo', photo: 1 } };
    session.crop = { photo: 1, x: 0, y: 0, w: 1, h: 1, quarterTurns: 0 };

    const stored = toStored(session);
    expect(stored).not.toHaveProperty('crop');
    expect(stored.proposals).toEqual([asked('title', 'Dune')]);
    expect(stored.proposals?.[0]).not.toBe(session.proposals[0]);
    expect(stored.cover).toEqual(session.cover);
    expect(structuredClone(stored)).toEqual(stored);

    const restored = newSession();
    restoreSession(restored, stored);
    expect(restored.proposals).toEqual(session.proposals);
    expect(restored.cover).toEqual(session.cover);
    expect(restored.set).toEqual(session.set);
    expect(restored.crop).toBeNull();
  });

  it('restores a conversation stored before the waiting ones were kept as having none', () => {
    const restored = newSession();
    restoreSession(restored, { messages: [{ role: 'you', text: 'hi' }], conversation: 't1' });
    expect(restored.proposals).toEqual([]);
    expect(restored.cover).toBeNull();
    expect(restored.set).toBeNull();
  });
});

describe('draftFromForm', () => {
  it('sends the form as it stands, leaving blank fields out', () => {
    const form = emptyForm();
    form.title = 'Dune';
    form.authors = ['Frank Herbert'];
    form.notes = '  ';
    expect(draftFromForm(form)).toMatchObject({ title: 'Dune', authors: ['Frank Herbert'], format: 'TradePaperback' });
    expect(JSON.parse(JSON.stringify(draftFromForm(form)))).not.toHaveProperty('notes');
  });
});

describe('source chips', () => {
  it('names every kind of source', () => {
    const photo = { field: 'title', value: 'Dune', source: { kind: 'photo', photo: 2 } };
    const catalogue = { field: 'isbn', value: '1', source: { kind: 'catalogue', resultId: 'ol-1' } };
    expect(sourceLabel(photo)).toBe('photo 2');
    expect(sourceLabel(catalogue)).toBe('catalogue');
    expect(sourceLabel(asked('title', 'Dune'))).toBe('you said');
    expect(sourceDetail(photo)).toBe('Read from photo 2.');
    expect(sourceDetail(catalogue)).toContain('ol-1');
    expect(sourceDetail(asked('title', 'Dune'))).toContain('told');
  });

  const web = (url?: string): ProposedChange => ({ field: 'title', value: 'Dune', source: { kind: 'web', url } });

  it('names a web source by its site and says where it was found', () => {
    const page = 'https://en.wikipedia.org/wiki/Dune_(novel)';
    expect(sourceLabel(web(page))).toBe('en.wikipedia.org');
    expect(sourceDetail(web(page))).toBe(`Found on the web at ${page}.`);
  });

  it('falls back to "web" for a missing, unreadable or non-http URL', () => {
    for (const url of [undefined, '', 'not a url', 'javascript:alert(1)']) {
      expect(sourceLabel(web(url))).toBe('web');
      expect(sourceDetail(web(url))).toBe('Found on the web.');
    }
  });
});

describe('applyProposals', () => {
  it('copies the proposals into the form and reports what it wrote', () => {
    const form = emptyForm();
    form.noIsbn = true;
    form.seriesId = 4;
    const applied = applyProposals(form, [
      asked('title', 'Dune'),
      asked('authors', 'Frank Herbert; Brian Herbert'),
      asked('format', 'Hardcover'),
      asked('isbn', '9780441172719'),
      asked('seriesName', 'Dune Chronicles'),
      asked('format-colour', 'red'),
    ]);
    expect(form).toMatchObject({
      title: 'Dune',
      authors: ['Frank Herbert', 'Brian Herbert'],
      format: 'Hardcover',
      isbn: '9780441172719',
      noIsbn: false,
      seriesName: 'Dune Chronicles',
      seriesId: null,
    });
    expect(Object.keys(applied)).toEqual(['title', 'authors', 'format', 'isbn', 'seriesName']);
  });

  it('skips a format the form does not have', () => {
    const form = emptyForm();
    expect(applyProposals(form, [asked('format', 'Scroll')])).toEqual({});
    expect(form.format).toBe('TradePaperback');
  });

  const library = [
    { id: 1, name: 'Reference', parentGenreId: null, parentName: null },
    { id: 2, name: 'Atlases', parentGenreId: 1, parentName: 'Reference' },
    { id: 3, name: 'Fantasy', parentGenreId: null, parentName: null },
  ];

  it('sets the category, and skips one the form does not have', () => {
    const form = emptyForm();
    expect(Object.keys(applyProposals(form, [asked('category', 'NonFiction')]))).toEqual(['category']);
    expect(form.category).toBe('NonFiction');
    expect(applyProposals(form, [asked('category', 'Atlas')])).toEqual({});
    expect(form.category).toBe('NonFiction');
    expect(proposalValue(asked('category', 'NonFiction'))).toBe('Non-Fiction');
  });

  it('adds proposed genres by name to the ones picked, never a parent beside its sub-genre', () => {
    const form = emptyForm();
    form.genreIds = [3];
    const applied = applyProposals(form, [asked('genres', 'reference; Atlases; Space Opera')], library);
    expect(form.genreIds).toEqual([3, 2]);
    expect(applied).toEqual({ genres: '3; 2' });

    form.genreIds = [2];
    applyProposals(form, [asked('genres', 'Reference')], library);
    expect(form.genreIds).toEqual([2]);
  });

  it('skips genres that are not in the list, and on a collection', () => {
    const form = emptyForm();
    expect(applyProposals(form, [asked('genres', 'Space Opera')], library)).toEqual({});
    form.isCollection = true;
    expect(applyProposals(form, [asked('genres', 'Fantasy')], library)).toEqual({});
    expect(form.genreIds).toEqual([]);
  });

  it('sends the category and the genre names in the draft', () => {
    const form = emptyForm();
    form.genreIds = [3, 2];
    expect(draftFromForm(form, library)).toMatchObject({ category: 'Fiction', genres: ['Atlases', 'Fantasy'] });
    expect(draftFromForm(emptyForm(), library)).not.toHaveProperty('genres', expect.anything());
  });

  it('sends the edition number and first published date in the draft, and no genres or date on a collection', () => {
    const form = emptyForm();
    form.genreIds = [3];
    form.editionNumber = '2';
    form.firstPublished = '1973';
    expect(draftFromForm(form, library)).toMatchObject({ editionNumber: '2', firstPublished: '1973', genres: ['Fantasy'] });
    form.isCollection = true;
    const draft = draftFromForm(form, library);
    expect(draft).toMatchObject({ editionNumber: '2' });
    expect(draft.genres).toBeUndefined();
    expect(draft.firstPublished).toBeUndefined();
  });

  it('fills the edition number, and the first published date unless the form is a collection', () => {
    const form = emptyForm();
    expect(applyProposals(form, [asked('editionNumber', '2'), asked('firstPublished', '1973-10')])).toEqual({
      editionNumber: '2',
      firstPublished: '1973-10',
    });
    expect(form.editionNumber).toBe('2');
    expect(form.firstPublished).toBe('1973-10');

    const collection = emptyForm();
    collection.isCollection = true;
    expect(applyProposals(collection, [asked('editionNumber', '3'), asked('firstPublished', '1973')])).toEqual({ editionNumber: '3' });
    expect(collection.firstPublished).toBe('');
  });

  it('keeps a field highlighted until the user changes it', () => {
    const form = emptyForm();
    const applied = applyProposals(form, [asked('title', 'Dune'), asked('publisher', 'Ace')]);
    expect(Object.keys(stillProposed(form, applied))).toEqual(['title', 'publisher']);

    form.publisher = 'Ace Books';
    expect(Object.keys(stillProposed(form, applied))).toEqual(['title']);
  });
});

describe('the conversation photos', () => {
  it('sends the page photos until a turn sends some, then keeps sending those', async () => {
    const session = newSession();
    const [first, second, later] = [new Blob(['1']), new Blob(['2']), new Blob(['3'])];
    const { POST, bodies } = client(reply('t1'), reply('t2'), reply('t3'));

    await sendTurn({ POST }, session, 'no photos yet', {}, []);
    await sendTurn({ POST }, session, 'here they are', {}, [first, second]);
    await sendTurn({ POST }, session, 'the page cleared its photos', {}, [later]);

    expect(bodies.map((body) => body.getAll('photos').length)).toEqual([0, 2, 2]);
    expect(session.photos).toEqual([first, second]);
  });

  it('are not fixed by a turn that failed, and start over clears them', async () => {
    const session = newSession();
    const photo = new Blob(['1']);
    await sendTurn(client(answer(502, {})), session, 'hi', {}, [photo]);
    expect(session.photos).toEqual([]);

    await sendTurn(client(reply('t1')), session, 'hi', {}, [photo]);
    expect(session.photos).toEqual([photo]);
    startOver(session);
    expect(session.photos).toEqual([]);
  });

  it('are not kept with the draft', async () => {
    const session = newSession();
    await sendTurn(client(reply('t1')), session, 'hi', {}, [new Blob(['1'])]);
    expect(toStored(session)).not.toHaveProperty('photos');
  });
});

describe('cover and crop offers', () => {
  const cover = { url: 'https://covers.openlibrary.org/b/id/1-M.jpg', source: { kind: 'catalogue', url: 'https://covers.openlibrary.org/b/id/1-M.jpg' } };
  const crop = { photo: 1, x: 0.1, y: 0.2, w: 0.5, h: 0.6, quarterTurns: 1 };

  it('keeps the offers across a turn that offers none, and replaces them when one does', async () => {
    const session = newSession();
    const other = { ...cover, url: 'https://covers.openlibrary.org/b/id/2-M.jpg' };
    const { POST } = client(
      answer(200, { reply: 'r', changes: [], conversation: 't1', cover, crop }),
      reply('t2'),
      answer(200, { reply: 'r', changes: [], conversation: 't3', cover: other }),
    );

    await sendTurn({ POST }, session, 'cover?', {}, []);
    expect(session.cover).toEqual(cover);
    expect(session.crop).toEqual(crop);

    await sendTurn({ POST }, session, 'thanks', {}, []);
    expect(session.cover).toEqual(cover);
    expect(session.crop).toEqual(crop);

    await sendTurn({ POST }, session, 'another?', {}, []);
    expect(session.cover).toEqual(other);
    expect(session.crop).toEqual(crop);
  });

  it('keeps a set offer across a turn that offers none, and describes and locates it', async () => {
    const set = { seriesName: 'Minerva Library', first: 2, last: 7, source: { kind: 'photo', photo: 1 } };
    const session = newSession();
    const { POST } = client(answer(200, { reply: 'r', changes: [], conversation: 't1', set }), reply('t2'));

    await sendTurn({ POST }, session, 'these?', {}, []);
    expect(session.set).toEqual(set);
    expect(setSummary(set)).toBe('Volumes 2 to 7 of Minerva Library');
    expect(setLocation(set)).toEqual({ path: '/series/add-set', query: { seriesName: 'Minerva Library', range: '2-7' } });
    expect(setSummary({ ...set, last: 2 })).toBe('Volume 2 of Minerva Library');
    expect(setLocation({ ...set, last: 2 }).query.range).toBe('2');

    await sendTurn({ POST }, session, 'thanks', {}, []);
    expect(session.set).toEqual(set);
  });

  it('names a cover by its site', () => {
    expect(coverHost(cover)).toBe('covers.openlibrary.org');
    expect(coverHost({ ...cover, url: 'not a url' })).toBe('an unknown site');
  });

  it('crops the named conversation photo with its box and turns', async () => {
    const session = newSession();
    const photo = new Blob(['1']);
    session.photos = [photo];

    expect(await cropProposed(session, crop)).toBe(croppedBlob);
    expect(cropToJpeg).toHaveBeenCalledWith(photo, { x: 0.1, y: 0.2, w: 0.5, h: 0.6 }, 1);
  });

  it('names the photo, box and turns of a crop, or nothing when the photo is gone', () => {
    const session = newSession();
    const photo = new Blob(['1']);
    session.photos = [photo];

    expect(cropSource(session, crop)).toEqual({ photo, box: { x: 0.1, y: 0.2, w: 0.5, h: 0.6 }, quarterTurns: 1 });
    expect(cropSource(newSession(), crop)).toBeNull();
  });

  it('makes no crop of a photo the conversation does not hold', async () => {
    vi.mocked(cropToJpeg).mockClear();
    expect(await cropProposed(newSession(), crop)).toBeNull();
    expect(cropToJpeg).not.toHaveBeenCalled();
  });
});
