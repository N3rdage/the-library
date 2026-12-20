import { enableAutoUnmount, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it } from 'vitest';
import KeepPhotosPicker from './KeepPhotosPicker.vue';
import type { KeptPhoto } from './keptPhotos';
import { maxEditionImages } from './editionImages';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const thumbnail = (name: string) => ({ blob: new Blob([name]), url: `blob:${name}` });

function mountPicker(thumbnails: { blob: Blob; url: string }[], kept: KeptPhoto[] = []) {
  const picker = mount(KeepPhotosPicker, {
    props: {
      thumbnails,
      modelValue: kept,
      disabled: false,
      'onUpdate:modelValue': (next: KeptPhoto[]) => picker.setProps({ modelValue: next }),
    },
    global: { plugins: [createBookcaseVuetify()] },
  });
  return picker;
}

const tick = (picker: ReturnType<typeof mountPicker>, index: number) =>
  picker.findAll('[data-test="keep-photo-tick"] input')[index]!.setValue(true);

describe('KeepPhotosPicker', () => {
  it('keeps nothing until a photo is ticked', () => {
    const picker = mountPicker([thumbnail('a'), thumbnail('b')]);

    expect(picker.findAll('[data-test="keep-photo"]')).toHaveLength(2);
    expect(picker.props('modelValue')).toEqual([]);
    expect(picker.find('[data-test="keep-photo-kind"]').exists()).toBe(false);
  });

  it('keeps a ticked photo as a front image and offers its kind', async () => {
    const first = thumbnail('a');
    const picker = mountPicker([first, thumbnail('b')]);

    await tick(picker, 0);

    expect(picker.props('modelValue')).toEqual([{ photo: first.blob, kind: 'Front' }]);
    expect(picker.findAll('[data-test="keep-photo-kind"]')).toHaveLength(1);
  });

  it('lets a ticked photo be unticked again', async () => {
    const first = thumbnail('a');
    const picker = mountPicker([first], [{ photo: first.blob, kind: 'Back' }]);

    await picker.get('[data-test="keep-photo-tick"] input').setValue(false);

    expect(picker.props('modelValue')).toEqual([]);
  });

  it('stops offering to keep more once an edition would hold too many', () => {
    const all = Array.from({ length: maxEditionImages + 1 }, (_, index) => thumbnail(String(index)));
    const picker = mountPicker(
      all,
      all.slice(0, maxEditionImages).map((one) => ({ photo: one.blob, kind: 'Other' })),
    );

    const ticks = picker.findAll('[data-test="keep-photo-tick"] input');
    expect((ticks[maxEditionImages]!.element as HTMLInputElement).disabled).toBe(true);
    expect((ticks[0]!.element as HTMLInputElement).disabled).toBe(false);
  });
});
