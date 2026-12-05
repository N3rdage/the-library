import type { components } from '../api/schema';
import { formatDay } from './bookDetailFormat';

export type OpenLoan = components['schemas']['OpenLoanResponse'];

export interface BorrowerLoans {
  borrowerName: string;
  loans: OpenLoan[];
}

// Open loans arrive ordered by borrower, then due date; each borrower becomes
// one group, in the order the server sent them.
export function groupByBorrower(loans: OpenLoan[]): BorrowerLoans[] {
  const groups: BorrowerLoans[] = [];
  for (const loan of loans) {
    const group = groups.find((g) => g.borrowerName === loan.borrowerName);
    if (group) group.loans.push(loan);
    else groups.push({ borrowerName: loan.borrowerName, loans: [loan] });
  }
  return groups;
}

export function bookCountLabel(count: number): string {
  return count === 1 ? '1 book' : `${count} books`;
}

export function dueLabel(dueOn: string | null | undefined): string {
  return dueOn ? `due ${formatDay(dueOn)}` : 'no return date';
}

export function hasDueDate(loans: OpenLoan[]): boolean {
  return loans.some((loan) => !!loan.dueOn);
}

export function loanCalendarHref(loanId: number | string): string {
  return `/api/loans/${loanId}/calendar.ics`;
}

export function borrowerCalendarHref(borrowerName: string): string {
  return `/api/loans/calendar.ics?borrower=${encodeURIComponent(borrowerName)}`;
}
