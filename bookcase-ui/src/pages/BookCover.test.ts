import coverSource from './BookCover.vue?raw';
import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import BookCover from './BookCover.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function mountCover(props: { src: string | null; alt?: string; width: number; height?: number }) {
  return mount(BookCover, { props, global: { plugins: [createBookcaseVuetify()] } });
}

// jsdom loads no images, so a test sets the size the browser would have read.
async function load(page: ReturnType<typeof mountCover>, width: number, height: number) {
  const image = page.get('[data-test="cover"]').element as HTMLImageElement;
  Object.defineProperty(image, 'naturalWidth', { value: width, configurable: true });
  Object.defineProperty(image, 'naturalHeight', { value: height, configurable: true });
  await page.get('[data-test="cover"]').trigger('load');
}

describe('BookCover', () => {
  it('shows the cover at the given size, with its alt text', () => {
    const page = mountCover({ src: 'https://covers.example/mort.jpg', alt: 'Cover of Mort', width: 40, height: 56 });

    const image = page.get('[data-test="cover"]');
    expect(image.attributes('src')).toBe('https://covers.example/mort.jpg');
    expect(image.attributes('alt')).toBe('Cover of Mort');
    expect(image.attributes('style')).toContain('width: 40px');
    expect(image.attributes('style')).toContain('height: 56px');
    expect(page.find('[data-test="no-cover"]').exists()).toBe(false);
  });

  it('keeps the image at its own aspect ratio when no height is given', () => {
    const page = mountCover({ src: 'https://covers.example/mort.jpg', width: 120 });

    expect(page.get('[data-test="cover"]').attributes('style')).toContain('height: auto');
  });

  it('shows the placeholder in the same box when there is no cover', () => {
    const page = mountCover({ src: null, width: 40, height: 56 });

    const placeholder = page.get('[data-test="no-cover"]');
    expect(placeholder.attributes('role')).toBe('img');
    expect(placeholder.attributes('aria-label')).toBe('No cover');
    expect(placeholder.attributes('style')).toContain('width: 40px');
    expect(placeholder.attributes('style')).toContain('height: 56px');
    expect(placeholder.find('.v-icon').exists()).toBe(true);
    expect(placeholder.text()).not.toContain('--');
    expect(page.find('[data-test="cover"]').exists()).toBe(false);
  });

  it('makes the placeholder 1.4 times as tall as wide when no height is given', () => {
    const page = mountCover({ src: null, width: 120 });

    expect(page.get('[data-test="no-cover"]').attributes('style')).toContain('height: 168px');
  });

  it('falls back to the placeholder when the image fails to load', async () => {
    const page = mountCover({ src: 'https://covers.example/gone.jpg', width: 40, height: 56 });

    await page.get('[data-test="cover"]').trigger('error');

    expect(page.find('[data-test="cover"]').exists()).toBe(false);
    expect(page.find('[data-test="no-cover"]').exists()).toBe(true);
  });

  it('treats a provider stand-in a pixel across as no cover', async () => {
    const page = mountCover({ src: 'https://covers.example/blank.jpg', width: 120 });

    await load(page, 1, 1);

    expect(page.find('[data-test="no-cover"]').exists()).toBe(true);
  });

  it('keeps a real cover once it has loaded', async () => {
    const page = mountCover({ src: 'https://covers.example/mort.jpg', width: 120 });

    await load(page, 300, 450);

    expect(page.find('[data-test="cover"]').exists()).toBe(true);
  });

  // jsdom does no layout, so check what keeps the cover from stretching beside a tall text column:
  // both the image and the placeholder carry the class whose rule sets align-self.
  it('keeps its own height inside a flex row instead of stretching', () => {
    const image = mountCover({ src: 'https://covers.example/mort.jpg', width: 120 });
    const none = mountCover({ src: null, width: 120 });

    expect(image.get('[data-test="cover"]').classes()).toContain('book-cover');
    expect(none.get('[data-test="no-cover"]').classes()).toContain('book-cover');
    expect(coverSource).toMatch(/\.book-cover\s*\{[^}]*align-self:\s*flex-start/);
  });

  it('tries again when the cover changes after a failure', async () => {
    const page = mountCover({ src: 'https://covers.example/gone.jpg', width: 40, height: 56 });
    await page.get('[data-test="cover"]').trigger('error');

    await page.setProps({ src: 'https://covers.example/mort.jpg' });

    expect(page.get('[data-test="cover"]').attributes('src')).toBe('https://covers.example/mort.jpg');
  });
});
