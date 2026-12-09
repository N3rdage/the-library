import type { OpenLoan } from './openLoans';

// A bar's width as a percentage of the longest bar in its list, as the classic
// Home scales them: the top row is full width.
export function barPercent(count: number, max: number): number {
  return max === 0 ? 0 : (count * 100) / max;
}

const dueBackLimit = 5;

// The open loans with a return date, soonest first and capped, plus how many
// have none ("N more out, no return date"). ISO dates sort as text.
export function dueBack(loans: OpenLoan[]): { shown: OpenLoan[]; openEnded: number } {
  const dated = loans.filter((loan) => !!loan.dueOn);
  dated.sort((a, b) => (a.dueOn ?? '').localeCompare(b.dueOn ?? ''));
  return { shown: dated.slice(0, dueBackLimit), openEnded: loans.length - dated.length };
}
