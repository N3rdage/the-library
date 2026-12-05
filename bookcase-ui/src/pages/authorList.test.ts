import { describe, expect, it } from 'vitest';
import { deletedMessage, filterAuthors, type AuthorRow } from './authorList';

function row(id: number, name: string, extra: Partial<AuthorRow> = {}): AuthorRow {
  return {
    id, name, canonicalAuthorId: null, canonicalName: null, aliasNames: [],
    workCount: 1, bookCount: 1, seriesCount: 0, isUnused: false, ...extra,
  };
}

const king = row(1, 'Stephen King', { aliasNames: ['Richard Bachman'] });
const bachman = row(2, 'Richard Bachman', { canonicalAuthorId: 1, canonicalName: 'Stephen King' });
const nobody = row(3, 'Nobody', { isUnused: true, workCount: 0, bookCount: 0 });
const all = [king, bachman, nobody];
const base = { search: '', showAliases: true, unusedOnly: false };

describe('filterAuthors', () => {
  it('shows everything by default', () => {
    expect(filterAuthors(all, base)).toEqual(all);
  });

  it('matches the name, ignoring case and surrounding spaces', () => {
    expect(filterAuthors(all, { ...base, search: '  STEPHEN ' })).toEqual([king]);
  });

  it('matches an alias name, so a pen name surfaces the canonical row', () => {
    expect(filterAuthors(all, { ...base, search: 'bachman', showAliases: false })).toEqual([king]);
    expect(filterAuthors(all, { ...base, search: 'bachman' })).toEqual([king, bachman]);
  });

  it('hides alias rows when the switch is off', () => {
    expect(filterAuthors(all, { ...base, showAliases: false })).toEqual([king, nobody]);
  });

  it('keeps only unused rows under unused only', () => {
    expect(filterAuthors(all, { ...base, unusedOnly: true })).toEqual([nobody]);
    expect(filterAuthors(all, { ...base, unusedOnly: true, search: 'king' })).toEqual([]);
  });
});

describe('deletedMessage', () => {
  it('pluralises', () => {
    expect(deletedMessage(1)).toBe('Deleted 1 unused author.');
    expect(deletedMessage(3)).toBe('Deleted 3 unused authors.');
  });
});
