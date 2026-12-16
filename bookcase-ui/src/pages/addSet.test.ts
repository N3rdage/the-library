import { describe, expect, it } from 'vitest';
import {
  addCount,
  confirmLabel,
  coverError,
  emptySetForm,
  previewSummary,
  skippedText,
  toAddRequest,
  toPreviewRequest,
  totalError,
} from './addSet';

describe('addSet', () => {
  it('has no preview request until a series and a range are given', () => {
    const form = emptySetForm();
    expect(toPreviewRequest(form)).toBeNull();
    form.seriesName = 'Comics';
    expect(toPreviewRequest(form)).toBeNull();
    form.range = ' 1-5 ';
    expect(toPreviewRequest(form)).toEqual({ seriesId: null, seriesName: 'Comics', range: '1-5' });
  });

  it('previews an existing series by id alone', () => {
    const form = emptySetForm(7);
    form.seriesName = 'Foundation';
    form.range = '1-3';
    expect(toPreviewRequest(form)).toEqual({ seriesId: 7, seriesName: null, range: '1-3' });
  });

  it('builds the add request for a new series', () => {
    const form = emptySetForm();
    form.seriesName = ' Comics ';
    form.seriesType = 'Collection';
    form.expectedCount = '180';
    form.contributors = [{ name: 'A', role: 'Author' }];
    form.publisher = ' ';
    form.coverUrl = 'https://example.org/c.jpg';
    form.range = '1 to 180';
    expect(toAddRequest(form)).toEqual({
      seriesId: null,
      seriesName: 'Comics',
      seriesType: 'Collection',
      expectedCount: 180,
      contributors: [{ name: 'A', role: 'Author' }],
      publisherName: null,
      format: 'Hardcover',
      condition: 'Good',
      coverUrl: 'https://example.org/c.jpg',
      category: 'Fiction',
      range: '1 to 180',
    });
  });

  it('sends an existing series by id with no name or total', () => {
    const form = emptySetForm(7);
    form.seriesName = 'Foundation';
    form.expectedCount = '99';
    const request = toAddRequest(form);
    expect(request.seriesId).toBe(7);
    expect(request.seriesName).toBeNull();
    expect(request.expectedCount).toBeNull();
  });

  it('checks the total and the cover address', () => {
    const form = emptySetForm();
    expect(totalError(form)).toBeUndefined();
    form.expectedCount = '0';
    expect(totalError(form)).toBeDefined();
    expect(coverError('')).toBeUndefined();
    expect(coverError('https://x.org/a.jpg')).toBeUndefined();
    expect(coverError('http://x.org/a.jpg')).toBeDefined();
  });

  it('words the preview and the confirm button', () => {
    const preview = { count: 3, existingVolumes: [2, 5], firstTitle: 'S, Volume 1', lastTitle: 'S, Volume 9' };
    expect(addCount(preview)).toBe(3);
    expect(addCount(null)).toBe(0);
    expect(previewSummary(preview)).toBe('This adds 3 books.');
    expect(previewSummary({ ...preview, count: 1 })).toBe('This adds 1 book.');
    expect(skippedText(preview)).toBe('Already in the series and skipped: 2, 5.');
    expect(skippedText({ ...preview, existingVolumes: [] })).toBe('');
    expect(confirmLabel(180)).toBe('Add 180 books');
    expect(confirmLabel(1)).toBe('Add 1 book');
    expect(confirmLabel(0)).toBe('Add 0 books');
  });
});
