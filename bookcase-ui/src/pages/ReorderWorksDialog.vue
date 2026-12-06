<script setup lang="ts">
import { ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import { mdiArrowDown, mdiArrowUp } from '../theme/icons';
import { problemText } from '../api/problemText';

export type OrderedWork = { id: number; title: string };

// Sets the order a book's works are shown in; Save sends the whole order.
const props = defineProps<{ bookId: number; works: OrderedWork[]; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const order = ref<OrderedWork[]>([]);
const saving = ref(false);
const error = ref('');

function api(): ApiClient {
  return props.client ?? getApiClient();
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  order.value = [...props.works];
  error.value = '';
}, { immediate: true });

function move(index: number, by: -1 | 1) {
  const next = [...order.value];
  const [moved] = next.splice(index, 1);
  next.splice(index + by, 0, moved!);
  order.value = next;
}

async function save() {
  saving.value = true;
  error.value = '';
  try {
    const { error: body, response } = await api().PUT('/api/books/{bookId}/works/order', {
      params: { path: { bookId: props.bookId } },
      body: { workIds: order.value.map((w) => w.id) },
    });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      error.value = (response.status === 404 && 'That book no longer exists.')
        || problemText(body)
        || `Could not save the order. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not save the order. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="480"
    scrollable
  >
    <v-card data-test="reorder-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        Reorder works
      </DialogTitle>
      <v-card-text>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="dialog-error"
        >
          {{ error }}
        </v-alert>
        <div
          v-for="(work, index) in order"
          :key="work.id"
          class="d-flex align-center"
          data-test="reorder-row"
        >
          <span class="flex-grow-1">{{ work.title }}</span>
          <v-btn
            :icon="mdiArrowUp"
            variant="text"
            size="small"
            :aria-label="`Move ${work.title} up`"
            :disabled="index === 0 || saving"
            data-test="move-up"
            @click="move(index, -1)"
          />
          <v-btn
            :icon="mdiArrowDown"
            variant="text"
            size="small"
            :aria-label="`Move ${work.title} down`"
            :disabled="index === order.length - 1 || saving"
            data-test="move-down"
            @click="move(index, 1)"
          />
        </div>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="reorder-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :loading="saving"
          data-test="reorder-save"
          @click="save"
        >
          Save
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
