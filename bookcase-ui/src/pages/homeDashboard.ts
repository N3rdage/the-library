// A bar's width as a percentage of the longest bar in its list, as the classic
// Home scales them: the top row is full width.
export function barPercent(count: number, max: number): number {
  return max === 0 ? 0 : (count * 100) / max;
}
