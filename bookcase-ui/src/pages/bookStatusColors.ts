import type { components } from '../api/schema';

type BookStatus = components['schemas']['BookStatus'];

// A book status's colour, as the Blazor Library's StatusColor names it.
// 'default' is the neutral chip StatusChip draws for Unread.
export const bookStatusColors: Record<BookStatus, string> = {
  Unread: 'default',
  Reading: 'primary',
  Read: 'success',
  Reference: 'tertiary',
};
