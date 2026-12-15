import type { BookSearchCandidate } from './lookupMapping';

export interface CandidateDetail {
  label: string;
  value: string;
}

export interface CandidateDetails {
  summary: string;
  details: CandidateDetail[];
}

function yearText(candidate: BookSearchCandidate): string | null {
  const earliest = candidate.earliestEditionYear == null ? null : Number(candidate.earliestEditionYear);
  const latest = candidate.latestEditionYear == null ? null : Number(candidate.latestEditionYear);
  if (earliest != null && latest != null) return earliest === latest ? String(earliest) : `${earliest}–${latest}`;
  if (candidate.firstPublishYear != null) return String(candidate.firstPublishYear);
  return null;
}

function text(value: string | null | undefined): string | null {
  const trimmed = value?.trim();
  return trimmed ? trimmed : null;
}

export function candidateDetails(candidate: BookSearchCandidate): CandidateDetails {
  const author = text(candidate.author);
  const year = yearText(candidate);
  const publishers = (candidate.publishers ?? []).map((name) => name.trim()).filter((name) => name.length > 0);
  const edition = text(candidate.editionStatement) ?? (candidate.editionNumber == null ? null : `Edition ${candidate.editionNumber}`);

  const fields: [string, string | null][] = [
    ['Subtitle', text(candidate.subtitle)],
    ['Author', author],
    ['Year', year],
    ['Publisher', publishers.length > 0 ? publishers.join(', ') : null],
    ['Format', text(candidate.format)],
    ['Edition', edition],
    ['ISBN', text(candidate.isbn)],
    ['Source', text(candidate.source)],
  ];

  return {
    summary: [author, year, publishers[0]].filter((part) => part != null).join(' · '),
    details: fields.flatMap(([label, value]) => (value == null ? [] : [{ label, value }])),
  };
}
