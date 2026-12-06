<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref } from 'vue';

// A text box that suggests existing records as the user types and still takes
// any text: a combobox whose suggestions are asked for 250 ms after the last
// keystroke, with an answer for text that has since changed dropped. The
// default model is the typed or picked text; bind `names` instead to hold a
// list of entered names as chips. `commit` carries the text when Enter is
// pressed or a suggestion is clicked, for a box that acts on a name rather
// than holding it.
const props = defineProps<{ fetchSuggestions: (text: string) => Promise<string[]> }>();
const text = defineModel<string>({ default: '' });
const names = defineModel<string[]>('names');
const emit = defineEmits<{ commit: [text: string] }>();

const suggestDelayMs = 250;

const items = ref<string[]>([]);
const multiple = computed(() => names.value !== undefined);
let latest = '';
let timer: ReturnType<typeof setTimeout> | undefined;

function onSearch(typed: string | null) {
  latest = (typed ?? '').trim();
  if (!multiple.value) text.value = typed ?? '';
  clearTimeout(timer);
  const asked = latest;
  if (!asked) {
    items.value = [];
    return;
  }
  timer = setTimeout(async () => {
    try {
      const found = await props.fetchSuggestions(asked);
      if (latest === asked) items.value = found;
    } catch {
      if (latest === asked) items.value = [];
    }
  }, suggestDelayMs);
}

function onModel(value: string | string[] | null) {
  if (Array.isArray(value)) names.value = value;
  else if (multiple.value) names.value = [];
  else text.value = value ?? '';
}

// The combobox settles on a highlighted suggestion after the key is handled.
async function onEnter() {
  await nextTick();
  if (!multiple.value) emit('commit', text.value);
}

onBeforeUnmount(() => clearTimeout(timer));
</script>

<template>
  <v-combobox
    :model-value="multiple ? names : text"
    :items="items"
    :multiple="multiple"
    :chips="multiple"
    :closable-chips="multiple"
    hide-no-data
    @update:model-value="onModel"
    @update:search="onSearch"
    @keydown.enter="onEnter"
  >
    <template #item="{ props: itemProps }">
      <v-list-item
        v-bind="itemProps"
        @click="emit('commit', String(itemProps.title))"
      />
    </template>
  </v-combobox>
</template>
