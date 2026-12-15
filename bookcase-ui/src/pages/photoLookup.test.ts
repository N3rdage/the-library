import { describe, expect, it, vi } from 'vitest';
import { emptyForm } from './addBookRules';
import { applyCandidate, fillBlanks, type BookSearchCandidate } from './lookupMapping';
import {
  formFromPhoto,
  formFromReading,
  rankCandidates,
  readPhotos,
  readingSummary,
  restorePhotos,
  uploadCoverAfterSave,
  uploadEditionCover,
  uploadEditionCoverAfterSave,
  type PhotoLookup,
} from './photoLookup';
import { fitWithin } from '../photos/resizeJpeg';

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function clientAnswering(...answers: Answer[]) {
  const post = vi.fn();
  answers.forEach((next) => post.mockResolvedValueOnce(next));
  return { client: { POST: post, GET: vi.fn() } as never, post };
}

const hints = { title: 'Dune', author: 'Frank Herbert', publisher: 'Ace', year: null, editionNumber: null };
const candidate = {
  title: 'Dune',
  subtitle: null,
  author: 'Frank Herbert',
  isEdition: true,
  isbn: '9780441172719',
  publishers: ['Chilton'],
  earliestEditionYear: 1965,
  latestEditionYear: 1965,
} as unknown as BookSearchCandidate;
const found = { existing: null, isbnMatch: null, candidates: [candidate], hints, asksYear: true, asksFormat: true } as unknown as PhotoLookup;

describe('readPhotos', () => {
  it('sends every photo in the photos field', async () => {
    const { client, post } = clientAnswering(answer(200, found));
    const reading = await readPhotos(client, [new Blob(['a']), new Blob(['b'])]);

    expect(reading).toEqual({ found });
    const [path, options] = post.mock.calls[0] as [string, { bodySerializer: () => FormData }];
    expect(path).toBe('/api/lookups/photo');
    expect(options.bodySerializer().getAll('photos')).toHaveLength(2);
  });

  it.each([
    [422, { detail: 'Could not read it.' }, 'Could not read it.'],
    [503, {}, 'Photo reading is not available because no AI provider is set up.'],
    [400, { errors: { photos: ['Send 1 to 4 photos.'] } }, 'Send 1 to 4 photos.'],
    [500, {}, 'The server answered 500. Your draft is kept.'],
  ])('explains a %i answer', async (status, body, message) => {
    const { client } = clientAnswering(answer(status, body));

    expect(await readPhotos(client, [new Blob(['a'])])).toEqual({ failure: message });
  });
});

describe('photo candidates', () => {
  it('re-ranks through the server with the answered year and format', async () => {
    const { client, post } = clientAnswering(answer(200, [candidate]));
    const ranked = await rankCandidates(client, found, { year: 1965, format: 'Hardcover' });

    expect(ranked).toEqual([candidate]);
    expect(post).toHaveBeenCalledWith('/api/lookups/photo/rank', {
      body: { candidates: [candidate], hints: { ...hints, year: 1965, format: 'Hardcover' } },
    });
  });

  it('does not rank without hints', async () => {
    const { client, post } = clientAnswering();

    expect(await rankCandidates(client, { ...found, hints: null }, { year: null, format: null })).toBeNull();
    expect(post).not.toHaveBeenCalled();
  });

  it('fills the form from a picked candidate, the photo filling blanks first', () => {
    const form = emptyForm();
    Object.assign(form, formFromPhoto(hints, { year: 1965, format: 'Hardcover' }));
    applyCandidate(form, candidate);

    expect(form).toMatchObject({
      title: 'Dune',
      authors: ['Frank Herbert'],
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1965',
      format: 'Hardcover',
    });
  });
});

describe('readingSummary', () => {
  const reading = (changes: Partial<PhotoLookup['reading']>) => ({ authors: [], contributors: [], ...changes }) as PhotoLookup['reading'];

  it('gives the title, subtitle, credits with their roles, publisher and year', () => {
    const full = reading({
      title: 'Poems',
      subtitle: 'Chiefly lyrical',
      publisher: 'Effingham Wilson',
      year: 1830,
      isbn: '9780000000002',
      editionNumber: 2,
      authors: ['Alfred Tennyson', 'Charles Tennyson'],
      contributors: [{ name: 'Ed Itor', role: 'Editor' }, { name: 'Ill Ustrator', role: 'Illustrator' }],
    });

    expect(readingSummary(full)).toBe(
      'Read from the photo: Poems: Chiefly lyrical; by Alfred Tennyson, Charles Tennyson; Ed Itor (Editor), Ill Ustrator (Illustrator); Effingham Wilson, 1830',
    );
  });

  it('leaves out the empty fields', () => {
    expect(readingSummary(reading({ subtitle: 'A novel', year: 1965 }))).toBe('Read from the photo: A novel; 1965');
    expect(readingSummary(reading({ title: 'Poems', contributors: [{ name: 'Ed Itor', role: 'Editor' }] }))).toBe(
      'Read from the photo: Poems; Ed Itor (Editor)',
    );
  });

  it('says so when nothing was read with confidence', () => {
    expect(readingSummary(reading({}))).toBe('Nothing was read from the photo with confidence.');
  });
});

describe('formFromReading', () => {
  const reading = (changes: Partial<PhotoLookup['reading']>) => ({ authors: [], contributors: [], ...changes }) as PhotoLookup['reading'];

  const noAnswers = { year: null, format: null };
  const full = reading({
    title: 'Dune',
    subtitle: 'A novel',
    isbn: '9780441172719',
    publisher: 'Ace',
    year: 1990,
    editionNumber: 2,
    authors: ['Ann', 'Bo'],
    contributors: [{ name: 'Ed Itor', role: 'Editor' }, { name: 'Ill Ustrator', role: 'Illustrator' }],
  });

  it('takes the edition, the authors and the other credits the server kept as confident', () => {
    const form = emptyForm();
    fillBlanks(form, formFromReading(full, noAnswers, false));

    expect(form).toMatchObject({
      title: 'Dune',
      subtitle: 'A novel',
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1990',
      editionNumber: '2',
      authors: ['Ann', 'Bo'],
      contributors: [
        { name: 'Ed Itor', role: 'Editor' },
        { name: 'Ill Ustrator', role: 'Illustrator' },
      ],
    });
  });

  it('uses the answered year and format when the photo gave none, and keeps what was typed', () => {
    const form = { ...emptyForm(), authors: ['Typed'], title: 'Mine' };
    fillBlanks(form, formFromReading(reading({ title: 'Dune', authors: ['Ann'] }), { year: 1965, format: 'Hardcover' }, false));

    expect(form).toMatchObject({ title: 'Mine', authors: ['Typed'], datePrinted: '1965', format: 'Hardcover' });
    expect(formFromReading(reading({}), noAnswers, false)).toEqual({});
  });

  it('leaves the subtitle and the credits to a collection\'s works', () => {
    expect(formFromReading(full, noAnswers, true)).toEqual({
      title: 'Dune',
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1990',
      editionNumber: '2',
    });
  });
});

describe('uploadCoverAfterSave', () => {
  it('uploads exactly one file in the cover field', async () => {
    const { client, post } = clientAnswering(answer(200, {}));

    expect(await uploadCoverAfterSave(client, 7, new Blob(['c']))).toBeNull();
    const [path, options] = post.mock.calls[0] as [string, { params: unknown; bodySerializer: () => FormData }];
    expect(path).toBe('/api/books/{bookId}/cover');
    expect(options.params).toEqual({ path: { bookId: 7 } });
    expect(options.bodySerializer().getAll('cover')).toHaveLength(1);
  });

  it('sends nothing when no cover was chosen', async () => {
    const { client, post } = clientAnswering();

    expect(await uploadCoverAfterSave(client, 7, null)).toBeNull();
    expect(post).not.toHaveBeenCalled();
  });

  it('reports a refused upload as saved but without a cover', async () => {
    const { client } = clientAnswering(answer(503, { detail: 'Cover storage is not configured.' }));

    expect(await uploadCoverAfterSave(client, 7, new Blob(['c']))).toBe(
      'The book was saved, but its cover photo was not uploaded (Cover storage is not configured). You can add it from the book later.',
    );
  });

  it('reports a network failure the same way', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('offline'));

    expect(await uploadCoverAfterSave({ POST: post, GET: vi.fn() } as never, 7, new Blob(['c']))).toMatch(
      /^The book was saved, but its cover photo was not uploaded because there is no signal/,
    );
  });
});

describe('uploadEditionCover', () => {
  it('uploads exactly one file in the cover field to the edition', async () => {
    const { client, post } = clientAnswering(answer(200, {}));

    expect(await uploadEditionCover(client, 5, new Blob(['c']))).toBeNull();
    const [path, options] = post.mock.calls[0] as [string, { params: unknown; bodySerializer: () => FormData }];
    expect(path).toBe('/api/editions/{editionId}/cover');
    expect(options.params).toEqual({ path: { editionId: 5 } });
    expect(options.bodySerializer().getAll('cover')).toHaveLength(1);
  });

  it('answers the server reason without its full stop', async () => {
    const { client } = clientAnswering(answer(502, { detail: 'Upload failed. Try again or check the file.' }));

    expect(await uploadEditionCover(client, 5, new Blob(['c']))).toEqual({ reason: 'Upload failed. Try again or check the file' });
  });

  it('answers the status when the problem has no text', async () => {
    const { client } = clientAnswering(answer(500, {}));

    expect(await uploadEditionCover(client, 5, new Blob(['c']))).toEqual({ reason: 'the server answered 500' });
  });

  it('answers offline when the request cannot be made', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('offline'));

    expect(await uploadEditionCover({ POST: post, GET: vi.fn() } as never, 5, new Blob(['c']))).toEqual({ offline: true });
  });
});

describe('uploadEditionCoverAfterSave', () => {
  it('sends nothing when no photo was chosen', async () => {
    const { client, post } = clientAnswering();

    expect(await uploadEditionCoverAfterSave(client, 5, null)).toBeNull();
    expect(post).not.toHaveBeenCalled();
  });

  it('is quiet when the upload worked', async () => {
    const { client } = clientAnswering(answer(200, {}));

    expect(await uploadEditionCoverAfterSave(client, 5, new Blob(['c']))).toBeNull();
  });

  it('reports a refused upload as saved but without a cover photo', async () => {
    const { client } = clientAnswering(answer(503, { detail: 'Cover storage is not configured.' }));

    expect(await uploadEditionCoverAfterSave(client, 5, new Blob(['c']))).toBe(
      'The edition was saved, but its cover photo was not uploaded (Cover storage is not configured). You can add it from the book later.',
    );
  });

  it('reports a network failure the same way', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('offline'));

    expect(await uploadEditionCoverAfterSave({ POST: post, GET: vi.fn() } as never, 5, new Blob(['c']))).toMatch(
      /^The edition was saved, but its cover photo was not uploaded because there is no signal/,
    );
  });
});

describe('restorePhotos', () => {
  it('keeps stored blobs', () => {
    const cover = new Blob(['c']);

    expect(restorePhotos({ lookup: [new Blob(['a'])], cover })).toMatchObject({ lost: false, photos: { cover } });
  });

  it('flags photos that did not come back as blobs', () => {
    expect(restorePhotos({ lookup: [{}], cover: null }).lost).toBe(true);
  });
});

describe('fitWithin', () => {
  it('scales the longest side down to the limit', () => {
    expect(fitWithin(4000, 3000, 1600)).toEqual({ width: 1600, height: 1200 });
    expect(fitWithin(900, 3600, 1600)).toEqual({ width: 400, height: 1600 });
  });

  it('never scales up', () => {
    expect(fitWithin(800, 600, 1600)).toEqual({ width: 800, height: 600 });
  });
});
