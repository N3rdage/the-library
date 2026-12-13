import { describe, expect, it } from 'vitest';
import type { LocationQuery } from 'vue-router';
import { authorPreview, editionHints, editionPreview, kindIntros, mergeNotice, workHints, workPreview } from './duplicateMerge';

const work = (id: number, extra: Record<string, unknown> = {}) => ({
  id, title: `Work ${id}`, subtitle: null, authorName: 'A', firstPublishedYear: null, genreNames: [],
  bookCount: 1, sampleBookTitles: [], coverArtUrl: null, hasSynopsis: false, ...extra,
});
const edition = (id: number, extra: Record<string, unknown> = {}) => ({
  id, isbn: null, format: 'TradePaperback', publisherName: null, datePrinted: null, datePrintedPrecision: 'Day',
  copyCount: 1, bookId: 5, bookTitle: 'Dune', coverArtUrl: null, ...extra,
});

describe('workHints', () => {
  it('lists what the loser would fill in', () => {
    const winner = work(1, { genreNames: ['Fantasy'] });
    const loser = work(2, { subtitle: 'A Tale', hasSynopsis: true, firstPublishedYear: 1990, genreNames: ['fantasy', 'Humour', 'Satire'] });

    expect(workHints(winner as never, loser as never)).toEqual([
      'Subtitle "A Tale"', 'Synopsis', 'First-published year 1990', '2 genres: Humour, Satire',
    ]);
  });

  it('says nothing when the winner already has it all', () => {
    const full = work(1, { subtitle: 'x', hasSynopsis: true, firstPublishedYear: 1990 });

    expect(workHints(full as never, work(2, { subtitle: 'y', hasSynopsis: true, firstPublishedYear: 1991 }) as never)).toEqual([]);
  });
});

describe('editionHints', () => {
  it('lists date, cover, publisher and ISBN the loser has and the winner lacks', () => {
    const loser = edition(2, { datePrinted: '2020-03-01', coverArtUrl: 'https://c/x.jpg', publisherName: 'Penguin', isbn: '978' });

    expect(editionHints(edition(1) as never, loser as never)).toEqual([
      'Date printed 1 Mar 2020', 'Cover image', 'Publisher "Penguin"', 'ISBN 978',
    ]);
    expect(editionHints(loser as never, edition(1) as never)).toEqual([]);
  });
});

describe('previews', () => {
  it('is null when a side is gone', () => {
    expect(workPreview({ lower: null, higher: work(2), incompatibilityReason: null, sharedBookCount: 0 })).toBeNull();
  });

  it('summarises an author merge for the chosen winner', () => {
    const lower = { id: 1, name: 'Stephen King', canonicalAuthorId: null, canonicalName: null, workCount: 3, aliasCount: 1, sampleWorkTitles: ['It'], coverArtUrl: null };
    const higher = { ...lower, id: 2, name: 'S King', workCount: 1, aliasCount: 0, canonicalAuthorId: 1, canonicalName: 'Stephen King' };
    const preview = authorPreview({ lower, higher, incompatibilityReason: null })!;

    expect(preview.cards[1].badge).toEqual({ text: 'alias of Stephen King', alias: true });
    expect(preview.cards[0].sample).toEqual({ label: 'Sample works:', titles: ['It'], more: 2 });
    expect(preview.summary(1)).toEqual({
      winner: 'Stephen King',
      text: 'Will reassign 1 work and 0 aliases from "S King" to the winner, then delete "S King".',
      hints: [],
    });
  });

  it('explains shared books and newly attached books for a work merge', () => {
    const preview = workPreview({
      lower: work(1, { bookCount: 4 }), higher: work(2, { bookCount: 3 }), incompatibilityReason: null, sharedBookCount: 1,
    })!;

    expect(preview.headsUp).toContain('1 book currently contains both of these Works.');
    expect(preview.summary(1).text).toBe(
      'Will delete "Work 2" (3 books). 2 books that only contained the loser will be attached to the winner. '
      + '1 book that already contain the winner will simply lose the loser attachment.',
    );
  });

  it('summarises an edition merge with the winner format and ISBN', () => {
    const preview = editionPreview({
      lower: edition(1, { isbn: '978' }), higher: edition(2, { copyCount: 2 }), incompatibilityReason: 'Different books.',
    } as never)!;

    expect(preview.incompatibility).toBe('Different books.');
    expect(preview.summary(1).winner).toBe('Trade Paperback · ISBN 978');
    expect(preview.summary(1).text).toBe('Will delete the loser and reassign 2 copies from it to the winner.');
  });
});

describe('mergeNotice', () => {
  const notice = (query: LocationQuery) => mergeNotice(query);

  it('words an author merge with the promotion', () => {
    expect(notice({ mergedAuthorWinner: 'King', mergedAuthorLoser: 'S King', worksReassigned: '1', aliasesReassigned: '2', promoted: '1' })).toEqual({
      tab: 'authors',
      message: 'Merged "S King" into "King" — 1 work, 2 aliases reassigned. "King" was promoted to canonical.',
    });
  });

  it('words a work merge with shared and auto-filled counts', () => {
    expect(notice({ mergedWorkWinner: 'W', mergedWorkLoser: 'L', booksReassigned: '2', booksAlreadyShared: '1', fieldsAutoFilled: '1' })).toEqual({
      tab: 'works',
      message: 'Merged "L" into "W" — 2 books reassigned, 1 already contained both (winner kept, loser dropped), 1 field auto-filled from loser.',
    });
  });

  it('words an edition merge', () => {
    expect(notice({ mergedEditionWinner: 'W', mergedEditionLoser: 'L', copiesReassigned: '1', editionFieldsAutoFilled: '0' })).toEqual({
      tab: 'editions',
      message: 'Merged "L" into "W" — 1 copy reassigned.',
    });
  });

  it('is null without a merge in the query', () => {
    expect(notice({})).toBeNull();
  });
});

describe('kindIntros', () => {
  it('names the fields a work merge fills (subtitle, year, synopsis), the genre union, and not series', () => {
    const intro = kindIntros.work;
    expect(intro).toContain('subtitle, first-published year, synopsis');
    expect(intro).toContain('genres will be unioned');
    expect(intro).not.toMatch(/series/i);
  });
});
