<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import RefusalNotice from './RefusalNotice.vue';
import { focusField, serverRefusal, showRefusal, withServerRefusal, type FieldsRoot, type Refusal } from './refusal';
import type { components } from '../api/schema';
import GenrePicker from './GenrePicker.vue';
import SuggestField from './SuggestField.vue';
import type { GenrePickerOption } from './pickerItems';

type Role = components['schemas']['AuthorRole'];
type Contributor = components['schemas']['ContributorInput'];

// Edit work: what the Blazor WorkEditDialog edits. The server is the authority
// on every rule; the checks here only keep Save from a sure refusal.
const props = defineProps<{ workId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

// Every role but Author, which is what the authors chips are.
const roles: Role[] = ['Editor', 'Translator', 'Illustrator', 'Adaptor', 'Compiler', 'Foreword', 'Contributor'];

const maxSuggestions = 10;

const loading = ref(false);
// True once the work has loaded; until then no field is blamed for anything.
const ready = ref(false);
const saving = ref(false);
const error = ref('');
const title = ref('');
const subtitle = ref('');
const authors = ref<string[]>([]);
const contributors = ref<Contributor[]>([]);
const contributorName = ref('');
const contributorRole = ref<Role>('Editor');
const firstPublished = ref('');
const genreIds = ref<number[]>([]);
const synopsis = ref('');
const genreOptions = ref<GenrePickerOption[]>([]);
const genresUnavailable = ref(false);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const canSave = computed(() => !loading.value && !saving.value && title.value.trim() !== '');

const fieldsEl = ref<FieldsRoot>(null);
const refusedAt = ref<Refusal | null>(null);
const serverFields = {
  title: { label: 'Title', target: 'work-title' },
  subtitle: { label: 'Subtitle', target: 'work-subtitle' },
  authors: { label: 'Authors', target: 'work-authors' },
  firstpublished: { label: 'First published', target: 'work-first-published' },
  synopsis: { label: 'Synopsis', target: 'work-synopsis-input' },
};
// Why Save is off, or what the server refused, beside the button.
const refusals = computed(() =>
  withServerRefusal(
    ready.value ? [{ label: 'Title', message: title.value.trim() === '' ? 'Title is required.' : '', target: 'work-title' }] : [],
    error.value,
    refusedAt.value,
  ),
);

// The endpoint has no search, so the author names are fetched once per open
// dialog and matched here: names containing the text, at most ten.
let authorNames: Promise<string[]> | undefined;
async function suggestAuthors(text: string): Promise<string[]> {
  authorNames ??= api().GET('/api/authors').then(({ data }) => (data ?? []).map((a) => a.name));
  const wanted = text.toLowerCase();
  try {
    return (await authorNames).filter((n) => n.toLowerCase().includes(wanted) && !authors.value.includes(n)).slice(0, maxSuggestions);
  } catch {
    authorNames = undefined;
    return [];
  }
}

function addContributor() {
  const name = contributorName.value.trim();
  if (!name) return;
  contributors.value = [...contributors.value, { name, role: contributorRole.value }];
  contributorName.value = '';
}

async function load() {
  loading.value = true;
  ready.value = false;
  error.value = '';
  try {
    const [form, genres] = await Promise.all([
      api().GET('/api/works/{workId}/edit-form', { params: { path: { workId: props.workId } } }),
      api().GET('/api/genres/options').catch(() => undefined),
    ]);
    if (!form.data) {
      error.value = form.response.status === 404 ? 'Work not found.' : `Could not load the work. The server answered ${form.response.status}.`;
      return;
    }
    title.value = form.data.title;
    subtitle.value = form.data.subtitle ?? '';
    authors.value = [...form.data.authors];
    contributors.value = [...form.data.contributors];
    firstPublished.value = form.data.firstPublished;
    genreIds.value = form.data.genreIds.map(Number);
    synopsis.value = form.data.synopsis ?? '';
    genreOptions.value = genres?.data ?? [];
    genresUnavailable.value = !genres?.data;
    ready.value = true;
  } catch {
    error.value = 'Could not reach the server. Check your connection and try again.';
  } finally {
    loading.value = false;
  }
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  authorNames = undefined;
  void load();
}, { immediate: true });

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  refusedAt.value = null;
  try {
    const { error: body, response } = await api().PUT('/api/works/{workId}', {
      params: { path: { workId: props.workId } },
      body: {
        title: title.value,
        subtitle: subtitle.value,
        authors: authors.value.map((a) => a.trim()).filter((a) => a !== ''),
        contributors: contributors.value,
        firstPublished: firstPublished.value,
        genreIds: genreIds.value,
        synopsis: synopsis.value,
      },
    });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      refusedAt.value = serverRefusal(body, `Could not save the work. The server answered ${response.status}.`, serverFields);
      error.value = refusedAt.value.message;
    }
  } catch {
    error.value = 'Could not save the work. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
  await showRefusal(fieldsEl.value, refusals.value);
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="600"
    scrollable
  >
    <v-card data-test="work-dialog">
      <DialogTitle @close="open = false">
        Edit work
      </DialogTitle>
      <v-card-text ref="fieldsEl">
        <v-text-field
          v-model="title"
          label="Title"
          :error-messages="title.trim() === '' ? 'Title is required.' : undefined"
          data-test="work-title"
        />
        <v-text-field
          v-model="subtitle"
          label="Subtitle"
          data-test="work-subtitle"
        />
        <SuggestField
          v-model:names="authors"
          :fetch-suggestions="suggestAuthors"
          label="Authors"
          hint="Type to find existing or create new. Leave blank for edited works (dictionaries, anthologies, etc.)"
          persistent-hint
          class="mb-4"
          data-test="work-authors"
        />
        <div class="text-body-small mb-1">
          Other contributors: editor, translator, illustrator, etc.
        </div>
        <div
          v-if="contributors.length"
          class="d-flex flex-wrap ga-1 mb-2"
        >
          <v-chip
            v-for="(c, index) in contributors"
            :key="`${index}-${c.role}-${c.name}`"
            closable
            data-test="work-contributor"
            @click:close="contributors = contributors.filter((_, i) => i !== index)"
          >
            {{ c.name }} ({{ c.role }})
          </v-chip>
        </div>
        <div class="d-flex ga-2 mb-2">
          <v-text-field
            v-model="contributorName"
            label="Name"
            density="compact"
            hide-details
            data-test="contributor-name"
            @keydown.enter.prevent="addContributor"
          />
          <v-select
            v-model="contributorRole"
            :items="roles"
            label="Role"
            density="compact"
            hide-details
            style="max-width: 11rem"
            data-test="contributor-role"
          />
          <v-btn
            :disabled="!contributorName.trim()"
            data-test="contributor-add"
            @click="addContributor"
          >
            Add
          </v-btn>
        </div>
        <v-text-field
          v-model="firstPublished"
          label="First published"
          hint="Year, 'Month Year', or full date (e.g. 1973, Oct 1973, 1973-10-12)."
          persistent-hint
          class="mb-4"
          data-test="work-first-published"
        />
        <GenrePicker
          v-model="genreIds"
          :options="genreOptions"
          :unavailable="genresUnavailable"
        />
        <v-textarea
          v-model="synopsis"
          label="Synopsis"
          hint="What the work is about. Leave blank for none."
          persistent-hint
          counter="4000"
          maxlength="4000"
          rows="4"
          data-test="work-synopsis-input"
        />
      </v-card-text>
      <RefusalNotice
        class="px-6"
        :items="refusals"
        data-test="dialog-error"
        @go-to="focusField(fieldsEl, $event)"
      />
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="work-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="work-save"
          @click="save"
        >
          Save
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
