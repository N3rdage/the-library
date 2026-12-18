import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';
import type { CropBox, QuarterTurns } from '../photos/cropBox';
import { cropToJpeg } from '../photos/cropJpeg';
import { categories, categoryItems, formatItems, formats, type AddBookForm } from './addBookRules';
import type { GenrePickerOption } from './pickerItems';

type Schemas = components['schemas'];
export type ProposedChange = Schemas['ProposedFieldChange'];
export type ProposedCover = Schemas['ProposedCover'];
export type ProposedCrop = Schemas['ProposedCrop'];
export type ProposedSet = Schemas['ProposedSet'];
type Client = Pick<ApiClient, 'POST'>;

// Mirrors the AddBookDraft record in BookTracker.Web/Services/Assistant/IAddBookAssistant.cs,
// which the turn route reads from the "draft" form field as JSON. The OpenAPI
// document describes that field as a string, so the shape is written out here.
export interface AddBookDraft {
  title?: string;
  subtitle?: string;
  authors?: string[];
  seriesName?: string;
  seriesOrder?: string;
  publisher?: string;
  datePrinted?: string;
  format?: string;
  isbn?: string;
  notes?: string;
  category?: string;
  genres?: string[];
  editionNumber?: string;
  firstPublished?: string;
}

export const maxMessageLength = 2000;
export const assistantDraftKey = 'add-book-assistant';

export interface ChatMessage {
  role: 'you' | 'assistant';
  text: string;
}

export type ProblemKind = 'rate' | 'expired' | 'failed' | 'invalid' | 'offline';

export interface AssistantSession {
  messages: ChatMessage[];
  // The token the last turn returned; null before the first turn and after a restart.
  conversation: string | null;
  // The proposed changes still waiting, one per field, until used, dismissed or
  // replaced by a later proposal for the same field.
  proposals: ProposedChange[];
  // The cover and crop offers still waiting, each until taken, dropped or replaced
  // by a later offer.
  cover: ProposedCover | null;
  crop: ProposedCrop | null;
  // The offer to open Add a set still waiting, until taken, dropped or replaced.
  set: ProposedSet | null;
  // The photos the conversation reads, fixed by the first turn that sends any. The
  // page clears its own once a photo lookup is applied, and a crop names one of
  // these. Kept in memory only, never with the draft.
  photos: Blob[];
  sending: boolean;
  problem: { kind: ProblemKind; text: string } | null;
  // The words of a turn that failed, kept so Retry can send them again.
  unsent: string | null;
  // False once the route has answered 503.
  available: boolean;
}

export function newSession(): AssistantSession {
  return {
    messages: [],
    conversation: null,
    proposals: [],
    cover: null,
    crop: null,
    set: null,
    photos: [],
    sending: false,
    problem: null,
    unsent: null,
    available: true,
  };
}

// What is kept with the form's draft: the words, the token and the proposals and
// offers still waiting. The crop is not kept, because the photos it names are held
// in memory only. A draft stored before the waiting ones were kept lacks them.
export interface StoredConversation {
  messages: ChatMessage[];
  conversation: string | null;
  proposals?: ProposedChange[];
  cover?: ProposedCover | null;
  set?: ProposedSet | null;
}

// Plain deep copies: IndexedDB cannot store the reactive proxies a session holds.
const plain = <T>(value: T): T => JSON.parse(JSON.stringify(value)) as T;

export function toStored(session: AssistantSession): StoredConversation {
  return {
    messages: session.messages.map((message) => ({ ...message })),
    conversation: session.conversation,
    proposals: plain(session.proposals),
    cover: session.cover ? plain(session.cover) : null,
    set: session.set ? plain(session.set) : null,
  };
}

export function restoreSession(session: AssistantSession, stored: StoredConversation | undefined) {
  session.messages = stored?.messages ?? [];
  session.conversation = stored?.conversation ?? null;
  session.proposals = stored?.proposals ?? [];
  session.cover = stored?.cover ?? null;
  session.set = stored?.set ?? null;
}

// A new proposal for a field replaces the waiting one in place; a new field is
// added at the end. Within one reply the last for a field wins.
export function mergeProposals(waiting: ProposedChange[], incoming: ProposedChange[]): ProposedChange[] {
  const merged = [...waiting];
  for (const change of incoming) {
    const index = merged.findIndex((candidate) => candidate.field === change.field);
    if (index >= 0) merged[index] = change;
    else merged.push(change);
  }
  return merged;
}

export function startOver(session: AssistantSession) {
  Object.assign(session, newSession(), { available: session.available });
}

// Blank fields are left out: the server reads a missing field as blank. The genres
// go by name, as the assistant knows the library's list.
export function draftFromForm(form: AddBookForm, genreOptions: GenrePickerOption[] = []): AddBookDraft {
  const text = (value: string) => (value.trim() === '' ? undefined : value);
  const genres = genreOptions.filter((option) => form.genreIds.includes(Number(option.id))).map((option) => option.name);
  return {
    title: text(form.title),
    subtitle: text(form.subtitle),
    authors: form.authors.length > 0 ? [...form.authors] : undefined,
    seriesName: text(form.seriesName),
    seriesOrder: text(form.seriesOrder),
    publisher: text(form.publisher),
    datePrinted: text(form.datePrinted),
    format: form.format,
    isbn: form.noIsbn ? undefined : text(form.isbn),
    notes: text(form.notes),
    category: form.category,
    genres: genres.length > 0 && !form.isCollection ? genres : undefined,
    editionNumber: text(form.editionNumber),
    firstPublished: form.isCollection ? undefined : text(form.firstPublished),
  };
}

// Mirrors the AddBookWaiting record in IAddBookAssistant.cs: what sits under "Waiting
// for you", sent with each turn so the assistant knows what the person sees.
export interface AddBookWaiting {
  fields: { field: string; value: string }[];
  cover: boolean;
  crop: boolean;
  set: boolean;
}

export function waitingFromSession(session: AssistantSession): AddBookWaiting {
  return {
    fields: session.proposals.map(({ field, value }) => ({ field, value })),
    cover: session.cover !== null,
    crop: session.crop !== null,
    set: session.set !== null,
  };
}

export function turnBody(
  message: string,
  draft: AddBookDraft,
  conversation: string | null,
  photos: Blob[],
  waiting: AddBookWaiting,
): FormData {
  const data = new FormData();
  data.append('message', message);
  data.append('draft', JSON.stringify(draft));
  data.append('waiting', JSON.stringify(waiting));
  if (conversation) data.append('conversation', conversation);
  photos.forEach((photo, index) => data.append('photos', photo, `photos-${index + 1}.jpg`));
  return data;
}

function fail(session: AssistantSession, kind: ProblemKind, text: string, unsent: string | null = null) {
  session.problem = { kind, text };
  session.unsent = unsent;
}

// One turn. The words join the conversation only when the server answered, so a
// failed turn leaves nothing half-said: Retry sends the same words again.
// `pagePhotos` are the page's lookup photos, sent until the conversation has its own.
export async function sendTurn(
  client: Client,
  session: AssistantSession,
  message: string,
  draft: AddBookDraft,
  pagePhotos: Blob[],
): Promise<boolean> {
  const text = message.trim();
  if (session.sending || text === '' || text.length > maxMessageLength) return false;
  session.sending = true;
  session.problem = null;
  session.unsent = null;
  const photos = session.photos.length > 0 ? session.photos : [...pagePhotos];
  try {
    const { data, error, response } = await client.POST('/api/assistant/add-book/turns', {
      body: { message: text },
      bodySerializer: () => turnBody(text, draft, session.conversation, photos, waitingFromSession(session)),
    });
    if (data) {
      session.messages.push({ role: 'you', text }, { role: 'assistant', text: data.reply });
      session.conversation = data.conversation;
      session.proposals = mergeProposals(session.proposals, data.changes);
      session.cover = data.cover ?? session.cover;
      session.crop = data.crop ?? session.crop;
      session.set = data.set ?? session.set;
      session.photos = photos;
      return true;
    }
    if (response.status === 503) session.available = false;
    else if (response.status === 429) fail(session, 'rate', 'That is too many turns. Wait a minute, then try again.', text);
    else if (response.status === 400 && (error as { errors?: Record<string, string[]> })?.errors?.conversation) {
      fail(session, 'expired', 'This conversation has expired. Start a new one.');
    } else if (response.status === 400) fail(session, 'invalid', problemText(error) || 'The assistant did not accept that.');
    else fail(session, 'failed', 'The assistant could not answer.', text);
  } catch {
    fail(session, 'offline', 'There is no signal, so the assistant could not answer.', text);
  } finally {
    session.sending = false;
  }
  return false;
}

// A web source's site, or null for a URL that is missing, unreadable or not http(s).
function webHost(url: string | null | undefined): string | null {
  if (!url) return null;
  try {
    const parsed = new URL(url);
    return parsed.protocol === 'https:' || parsed.protocol === 'http:' ? parsed.hostname || null : null;
  } catch {
    return null;
  }
}

const quarterTurns: QuarterTurns[] = [0, 1, 2, 3];

// The site a proposed cover comes from, shown as plain text beside it.
export function coverHost(cover: ProposedCover): string {
  return webHost(cover.url) ?? 'an unknown site';
}

// "Volumes 2 to 7 of Minerva Library", or "Volume 2 of ..." for a single one.
export function setSummary(set: ProposedSet): string {
  const first = Number(set.first);
  const last = Number(set.last);
  return first === last ? `Volume ${first} of ${set.seriesName}` : `Volumes ${first} to ${last} of ${set.seriesName}`;
}

// Where Add a set opens for an offered set, with the series and range filled in.
export function setLocation(set: ProposedSet): { path: string; query: { seriesName: string; range: string } } {
  const first = Number(set.first);
  const last = Number(set.last);
  return {
    path: '/series/add-set',
    query: { seriesName: set.seriesName, range: first === last ? String(first) : `${first}-${last}` },
  };
}

// The photo a proposed crop names, with the model's box and turns, read one way
// for the preview and for the hand-adjust dialog; null when the photo is not here
// (after a reload).
export function cropSource(
  session: AssistantSession,
  crop: ProposedCrop,
): { photo: Blob; box: CropBox; quarterTurns: QuarterTurns } | null {
  const photo = session.photos[Number(crop.photo) - 1];
  if (!photo) return null;
  const turns = quarterTurns.find((turn) => turn === Number(crop.quarterTurns)) ?? 0;
  const box = { x: Number(crop.x), y: Number(crop.y), w: Number(crop.w), h: Number(crop.h) };
  return { photo, box, quarterTurns: turns };
}

// The proposed crop of one of the conversation's photos, made in the browser with
// the same code as the crop dialog; null when the photo is not here.
export async function cropProposed(session: AssistantSession, crop: ProposedCrop): Promise<Blob | null> {
  const source = cropSource(session, crop);
  return source && cropToJpeg(source.photo, source.box, source.quarterTurns);
}

// Where a change came from, in the words of its chip. Both are plain text.
export function sourceLabel(change: { source: ProposedChange['source'] }): string {
  if (change.source.kind === 'photo') return `photo ${change.source.photo ?? ''}`.trim();
  if (change.source.kind === 'catalogue') return 'catalogue';
  if (change.source.kind === 'web') return webHost(change.source.url) ?? 'web';
  return 'you said';
}

export function sourceDetail(change: { source: ProposedChange['source'] }): string {
  if (change.source.kind === 'photo') return `Read from ${sourceLabel(change)}.`;
  if (change.source.kind === 'catalogue') return `From a catalogue result (${change.source.resultId ?? 'no id'}).`;
  if (change.source.kind === 'web') {
    return webHost(change.source.url) ? `Found on the web at ${change.source.url}.` : 'Found on the web.';
  }
  return 'From what you told the assistant.';
}

const fieldLabels: Record<string, string> = {
  title: 'Title',
  subtitle: 'Subtitle',
  authors: 'Authors',
  seriesName: 'Series',
  seriesOrder: 'Series order',
  publisher: 'Publisher',
  datePrinted: 'Date printed',
  format: 'Format',
  isbn: 'ISBN',
  notes: 'Notes',
  category: 'Category',
  genres: 'Genres',
  editionNumber: 'Edition number',
  firstPublished: 'First published',
};

export function fieldLabel(field: string): string {
  return fieldLabels[field] ?? field;
}

// A proposal's value as the person reads it: a format or category by its title, the rest as sent.
export function proposalValue(change: { field: string; value: string }): string {
  if (change.field === 'category') return categoryItems.find((item) => item.value === change.value)?.title ?? change.value;
  if (change.field !== 'format') return change.value;
  return formatItems.find((item) => item.value === change.value)?.title ?? change.value;
}

export interface Span {
  text: string;
  bold: boolean;
}

export type ReplyBlock = { kind: 'para'; spans: Span[] } | { kind: 'list'; items: Span[][] };

// Emphasis and "- " lists only, as data: no HTML is read, so markup stays
// literal text. Heading markers at a line start are dropped; a stray "**" stays.
function spansOf(line: string): Span[] {
  const spans: Span[] = [];
  const parts = line.split('**');
  // An odd count of markers leaves the last one unmatched: it stays as text.
  const pairedParts = parts.length % 2 === 1 ? parts.length : parts.length - 1;
  let plain = '';
  parts.forEach((part, index) => {
    if (index >= pairedParts) {
      plain += `**${part}`;
      return;
    }
    if (index % 2 === 0) {
      plain += part;
      return;
    }
    if (plain !== '') spans.push({ text: plain, bold: false });
    plain = '';
    if (part !== '') spans.push({ text: part, bold: true });
  });
  if (plain !== '') spans.push({ text: plain, bold: false });
  return spans;
}

export function replyBlocks(text: string): ReplyBlock[] {
  const blocks: ReplyBlock[] = [];
  for (const raw of text.split('\n')) {
    const line = raw.trim();
    if (line === '') continue;
    const bullet = /^(?:[-*•])\s+(.*)$/.exec(line);
    if (bullet) {
      const last = blocks[blocks.length - 1];
      const item = spansOf(bullet[1] ?? '');
      if (last?.kind === 'list') last.items.push(item);
      else blocks.push({ kind: 'list', items: [item] });
      continue;
    }
    const spans = spansOf(line.replace(/^#+\s*/, ''));
    if (spans.length > 0) blocks.push({ kind: 'para', spans });
  }
  return blocks;
}

// The form fields a proposal fills, each with the value as the form holds it.
export type Applied = Record<string, string>;

function formValue(form: AddBookForm, field: string): string {
  const value = (form as unknown as Record<string, unknown>)[field === 'genres' ? 'genreIds' : field];
  return Array.isArray(value) ? value.join('; ') : String(value);
}

// The picked genres with any that another pick descends from taken out: a parent
// genre is not carried beside its own sub-genre.
function withoutAncestors(ids: number[], options: GenrePickerOption[]): number[] {
  const parentOf = new Map(options.map((option) => [Number(option.id), option.parentGenreId === null ? null : Number(option.parentGenreId)]));
  const ancestors = new Set<number>();
  for (const id of ids) {
    const seen = new Set([id]);
    for (let parent = parentOf.get(id) ?? null; parent !== null && !seen.has(parent); parent = parentOf.get(parent) ?? null) {
      seen.add(parent);
      ancestors.add(parent);
    }
  }
  return ids.filter((id) => !ancestors.has(id));
}

// The proposed genre names that are in the library's list join the genres picked;
// a name that is not there is left out.
function applyGenres(form: AddBookForm, value: string, options: GenrePickerOption[]): boolean {
  const names = value.split(';').map((name) => name.trim().toLowerCase()).filter((name) => name !== '');
  const proposedIds = options.filter((option) => names.includes(option.name.toLowerCase())).map((option) => Number(option.id));
  if (proposedIds.length === 0) return false;
  form.genreIds = withoutAncestors([...new Set([...form.genreIds, ...proposedIds])], options);
  return true;
}

// Copies the proposals into the form and returns what was written, so the page
// can highlight those fields. A field the form does not have, or a format or
// category that is not one of its own, is skipped, and so are the first-published
// date and genres when the form is a collection (they sit on its works) or none is in the list; an ISBN
// turns the form's "No ISBN" off.
export function applyProposals(form: AddBookForm, changes: ProposedChange[], genreOptions: GenrePickerOption[] = []): Applied {
  const applied: Applied = {};
  for (const { field, value } of changes) {
    if (!(field in fieldLabels)) continue;
    if (field === 'authors') form.authors = value.split(';').map((name) => name.trim()).filter((name) => name !== '');
    else if (field === 'format') {
      const format = formats.find((candidate) => candidate === value);
      if (!format) continue;
      form.format = format;
    } else if (field === 'category') {
      const category = categories.find((candidate) => candidate === value);
      if (!category) continue;
      form.category = category;
    } else if (field === 'genres') {
      if (form.isCollection || !applyGenres(form, value, genreOptions)) continue;
    } else if (field === 'firstPublished' && form.isCollection) {
      continue;
    } else {
      (form as unknown as Record<string, unknown>)[field] = value;
      if (field === 'seriesName') form.seriesId = null;
      if (field === 'isbn') form.noIsbn = false;
    }
    applied[field] = formValue(form, field);
  }
  return applied;
}

// The proposed fields the user has not touched: those still holding what was written.
export function stillProposed(form: AddBookForm, applied: Applied): Applied {
  return Object.fromEntries(Object.entries(applied).filter(([field, value]) => formValue(form, field) === value));
}
