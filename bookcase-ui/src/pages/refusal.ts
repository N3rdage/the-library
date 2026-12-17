import { nextTick } from 'vue';

// What a form says beside its Save or Add button when it cannot go ahead: the
// message, the field's name for the "Go to" button (null when no one field is
// to blame) and the data-test of the field's input ('' or null where the field
// is part of a picker).
export type Refusal = { label: string | null; message: string; target: string | null };

// The server's first message, tied to a field when its error key names one
// (keys are matched without regard to case).
export function serverRefusal(body: unknown, fallback: string, fields: Record<string, { label: string; target: string }> = {}): Refusal {
  const problem = body as { errors?: Record<string, string[]>; detail?: string } | undefined;
  const first = problem?.errors ? Object.entries(problem.errors)[0] : undefined;
  const field = first ? fields[first[0].toLowerCase()] : undefined;
  return { label: field?.label ?? null, message: first?.[1][0] ?? problem?.detail ?? fallback, target: field?.target ?? null };
}

// The fields that break a rule (those with a message), then the server's refusal or error.
export function withServerRefusal(fields: Refusal[], message: string, at: Refusal | null): Refusal[] {
  const found = fields.filter((field) => field.message !== '');
  return message === '' ? found : [...found, { label: at?.label ?? null, message, target: at?.target ?? null }];
}

// The element holding the fields: a plain one, or a component's template ref.
export type FieldsRoot = HTMLElement | { $el: HTMLElement } | null;

// Scrolls to a field and focuses it; with no field of that name, to the first one in error.
export function focusField(holder: FieldsRoot, target: string | null) {
  const root = holder && '$el' in holder ? holder.$el : holder;
  if (!root) return;
  const field =
    (target ? root.querySelector<HTMLElement>(`[data-test="${target}"]`) : null) ??
    root.querySelector<HTMLElement>('.v-input--error');
  if (!field) return;
  if (typeof field.scrollIntoView === 'function') field.scrollIntoView({ block: 'center' });
  const control = field.matches('input, textarea') ? field : field.querySelector<HTMLElement>('input, textarea, [tabindex]');
  control?.focus({ preventScroll: true });
}

// After a refusal, the first field named in it takes the scroll and the focus.
export async function showRefusal(holder: FieldsRoot, refusals: Refusal[]) {
  await nextTick();
  const first = refusals.find((refusal) => refusal.label !== null);
  if (first) focusField(holder, first.target);
}
