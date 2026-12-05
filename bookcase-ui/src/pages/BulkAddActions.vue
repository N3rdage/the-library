<script setup lang="ts">
import { mdiClose } from '../theme/icons';
import type { BulkRow } from './bulkAdd';

defineProps<{ row: BulkRow }>();
defineEmits<{ accept: []; followUp: []; skip: []; remove: [] }>();
</script>

<template>
  <div class="d-flex flex-wrap align-center ga-1">
    <template v-if="row.action === 'pending'">
      <template v-if="row.status === 'found'">
        <v-btn
          size="small"
          variant="outlined"
          color="success"
          :disabled="row.busy"
          :data-test="row.owned ? 'add-copy' : 'accept'"
          @click="$emit('accept')"
        >
          {{ row.owned ? 'Add copy' : 'Accept' }}
        </v-btn>
        <v-btn
          v-if="row.owned"
          size="small"
          variant="outlined"
          :disabled="row.busy"
          data-test="skip"
          @click="$emit('skip')"
        >
          Skip
        </v-btn>
        <v-btn
          size="small"
          variant="outlined"
          color="warning"
          :disabled="row.busy"
          data-test="follow-up"
          @click="$emit('followUp')"
        >
          Follow-up
        </v-btn>
      </template>
      <v-btn
        v-else-if="row.status === 'notFound'"
        size="small"
        variant="outlined"
        color="warning"
        :disabled="row.busy"
        data-test="follow-up"
        @click="$emit('followUp')"
      >
        Add as follow-up
      </v-btn>
    </template>
    <span
      v-else
      data-test="done"
    >Done</span>
    <v-btn
      :icon="mdiClose"
      size="small"
      variant="text"
      color="error"
      :disabled="row.busy"
      :aria-label="`Remove ${row.title || row.isbn} from grid`"
      data-test="remove"
      @click="$emit('remove')"
    />
    <p
      v-if="row.error"
      class="text-error w-100"
      data-test="row-error"
    >
      {{ row.error }}
    </p>
  </div>
</template>
