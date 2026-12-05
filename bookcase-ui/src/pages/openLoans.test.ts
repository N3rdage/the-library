import { describe, expect, it } from 'vitest';
import {
  bookCountLabel,
  borrowerCalendarHref,
  dueLabel,
  groupByBorrower,
  hasDueDate,
  loanCalendarHref,
  type OpenLoan,
} from './openLoans';

function loan(loanId: number, borrowerName: string, dueOn: string | null = null): OpenLoan {
  return {
    loanId, copyId: loanId, bookId: loanId, title: `Book ${loanId}`, author: null, coverUrl: null,
    borrowerName, lentOn: '2026-03-01', dueOn, copyLabel: null, isOverdue: false,
  };
}

describe('groupByBorrower', () => {
  it('groups each borrower in the order the server sent them', () => {
    const groups = groupByBorrower([loan(1, 'Ann'), loan(2, 'Ann'), loan(3, 'Bob')]);

    expect(groups.map((g) => [g.borrowerName, g.loans.map((l) => l.loanId)])).toEqual([['Ann', [1, 2]], ['Bob', [3]]]);
  });

  it('keeps names that differ only in case apart', () => {
    expect(groupByBorrower([loan(1, 'ann'), loan(2, 'Ann')])).toHaveLength(2);
  });

  it('answers no groups for no loans', () => {
    expect(groupByBorrower([])).toEqual([]);
  });
});

describe('labels', () => {
  it('counts books', () => {
    expect([1, 2, 5].map(bookCountLabel)).toEqual(['1 book', '2 books', '5 books']);
  });

  it('words the return date', () => {
    expect(dueLabel('2026-03-15')).toBe('due 15 Mar 2026');
    expect(dueLabel(null)).toBe('no return date');
  });

  it('finds a due date among a borrower\'s loans', () => {
    expect(hasDueDate([loan(1, 'Ann'), loan(2, 'Ann', '2026-03-15')])).toBe(true);
    expect(hasDueDate([loan(1, 'Ann')])).toBe(false);
  });
});

describe('calendar links', () => {
  it('addresses one loan', () => {
    expect(loanCalendarHref(7)).toBe('/api/loans/7/calendar.ics');
  });

  it('encodes the borrower name', () => {
    expect(borrowerCalendarHref('Ann & Bob/Co')).toBe('/api/loans/calendar.ics?borrower=Ann%20%26%20Bob%2FCo');
  });
});
