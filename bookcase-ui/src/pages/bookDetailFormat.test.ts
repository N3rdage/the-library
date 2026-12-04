import { describe, expect, it } from 'vitest';
import { isOverdue } from './bookDetailFormat';

describe('isOverdue', () => {
  it('is overdue only when the due day is before today', () => {
    expect(isOverdue('2026-03-31', '2026-04-01')).toBe(true);
    expect(isOverdue('2026-04-01', '2026-04-01')).toBe(false);
    expect(isOverdue('2026-04-02', '2026-04-01')).toBe(false);
  });

  it('reads only the date part of a timestamp', () => {
    expect(isOverdue('2026-03-31T23:59:59', '2026-04-01')).toBe(true);
    expect(isOverdue('2026-04-01T00:00:00', '2026-04-01')).toBe(false);
  });

  it('is never overdue without a due date', () => {
    expect(isOverdue(null, '2026-04-01')).toBe(false);
    expect(isOverdue(undefined, '2026-04-01')).toBe(false);
    expect(isOverdue('', '2026-04-01')).toBe(false);
  });
});
