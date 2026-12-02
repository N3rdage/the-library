import { apiFetch } from './http';

export const authMePath = '/.auth/me';

export type CurrentUser =
  | { kind: 'signed-in'; name: string }
  // No Easy Auth in front of the app: /.auth/me answers 404 under local development.
  | { kind: 'local-development' };

interface EasyAuthClaim {
  typ?: unknown;
  val?: unknown;
}

interface EasyAuthIdentity {
  user_id?: unknown;
  user_claims?: unknown;
}

function claimValue(claims: unknown, type: string): string | undefined {
  if (!Array.isArray(claims)) {
    return undefined;
  }
  const claim = (claims as EasyAuthClaim[]).find((c) => c.typ === type);
  return typeof claim?.val === 'string' && claim.val.trim() !== '' ? claim.val : undefined;
}

export function displayNameFrom(body: unknown): string {
  const first: EasyAuthIdentity | undefined = Array.isArray(body) ? (body[0] as EasyAuthIdentity) : undefined;
  if (first === undefined || first === null || typeof first !== 'object') {
    throw new Error('/.auth/me returned no signed-in identity.');
  }
  const name = claimValue(first.user_claims, 'name');
  if (name !== undefined) {
    return name;
  }
  if (typeof first.user_id === 'string' && first.user_id.trim() !== '') {
    return first.user_id;
  }
  throw new Error('/.auth/me returned an identity with neither a name claim nor a user id.');
}

export async function fetchCurrentUser(fetcher: typeof apiFetch = apiFetch): Promise<CurrentUser> {
  const response = await fetcher(authMePath);
  if (response.status === 404) {
    return { kind: 'local-development' };
  }
  if (!response.ok) {
    throw new Error(`/.auth/me answered ${response.status}.`);
  }
  return { kind: 'signed-in', name: displayNameFrom(await response.json()) };
}
