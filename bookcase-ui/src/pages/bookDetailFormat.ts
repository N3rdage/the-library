const monthNames = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

// "2026-03-01" or "2026-03-01T00:00:00" as "1 Mar 2026", the Blazor page's
// "d MMM yyyy". Only the date part is read, so no time zone can shift the day.
export function formatDay(value: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(value);
  if (!match) return value;
  return `${Number(match[3])} ${monthNames[Number(match[2]) - 1]} ${match[1]}`;
}

// "AsNew" as "As New", "VeryGood" as "Very Good".
export function splitWords(value: string): string {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2');
}

// "3rd ed.", as OrdinalFormatter.OrdinalEdition.
export function ordinalEdition(n: number): string {
  const mod100 = n % 100;
  const suffix = mod100 >= 11 && mod100 <= 13 ? 'th' : ({ 1: 'st', 2: 'nd', 3: 'rd' } as Record<number, string>)[n % 10] ?? 'th';
  return `${n}${suffix} ed.`;
}

// "Donated · 3 Nov 2026", or just the reason when no date is recorded.
export function removalLabel(disposition: string, removedOn: string | null | undefined): string {
  return removedOn ? `${disposition} · ${formatDay(removedOn)}` : disposition;
}

// A due date before today (both as yyyy-mm-dd) is overdue.
export function isOverdue(dueOn: string | null | undefined, today: string): boolean {
  return !!dueOn && dueOn.slice(0, 10) < today;
}
