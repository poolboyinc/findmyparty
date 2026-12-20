// Applying to host, and the admin's side of it: what the form checks, what the Me row says, how the
// admin card words things. Pure (no React Native, type-only imports), tested in
// services/__tests__/hostApplication.test.mjs.

import type {
  HostApplication,
  HostApplicationInput,
  HostApplicationRole,
  HostPartyStatusName,
  OnboardHostInput,
} from '../../types/api.ts';

export const APPLICATION_ROLES: readonly { value: HostApplicationRole; label: string }[] = [
  { value: 'owner', label: 'Owner' },
  { value: 'manager', label: 'Manager' },
  { value: 'promoter', label: 'Promoter' },
];

export function roleLabel(role: string | null | undefined): string {
  return APPLICATION_ROLES.find((option) => option.value === role)?.label ?? 'Not given';
}

/** A picked place on the map. `ring` is the building's outline when one was found under the finger. */
export type PickedPlace = { latitude: number; longitude: number; ring: number[][] | null };

/** The form as typed. Every field is the raw text; `toApplicationInput` cleans it. */
export type ApplicationDraft = {
  venueName: string;
  place: PickedPlace | null;
  address: string;
  role: HostApplicationRole | null;
  phone: string;
  instagram: string;
  nights: string;
  capacity: string;
  note: string;
};

export const EMPTY_DRAFT: ApplicationDraft = {
  venueName: '',
  place: null,
  address: '',
  role: null,
  phone: '',
  instagram: '',
  nights: '',
  capacity: '',
  note: '',
};

export const LIMITS = {
  venueName: 120,
  address: 200,
  phone: 30,
  instagram: 30,
  nights: 60,
  capacity: 6,
  note: 500,
} as const;

export type ApplicationErrors = Partial<Record<'venueName' | 'place' | 'role' | 'phone' | 'instagram' | 'capacity', string>>;

/** Digits in the phone number, with or without spaces, dashes, dots, brackets or a leading +. */
function phoneDigits(raw: string): string | null {
  const trimmed = raw.trim();
  if (!/^\+?[\d\s\-().]+$/.test(trimmed)) return null;
  return trimmed.replace(/\D/g, '');
}

/** "@kula.club", "instagram.com/kula.club/" or "kula.club" → "kula.club". Null when it is not a handle. */
export function instagramHandle(raw: string | null | undefined): string | null {
  if (!raw) return null;
  let value = raw.trim();
  value = value.replace(/^(https?:\/\/)?(www\.)?instagram\.com\//i, '');
  value = value.replace(/^@/, '').replace(/[/?#].*$/, '');
  return /^[A-Za-z0-9._]{1,30}$/.test(value) ? value : null;
}

export function instagramUrl(raw: string | null | undefined): string | null {
  const handle = instagramHandle(raw);
  return handle ? `https://instagram.com/${handle}` : null;
}

/** "tel:+38267123456" for the phone as typed, or null when it holds no digits. */
export function telUrl(raw: string | null | undefined): string | null {
  if (!raw) return null;
  const plus = raw.trim().startsWith('+') ? '+' : '';
  const digits = raw.replace(/\D/g, '');
  return digits ? `tel:${plus}${digits}` : null;
}

/** A whole number of guests, or null when left empty. NaN when typed but not a number. */
function capacityOf(raw: string): number | null {
  const value = raw.trim();
  if (!value) return null;
  return /^\d+$/.test(value) ? Number(value) : NaN;
}

/** What is wrong with the form, field by field. Empty when it can be sent. */
export function checkApplication(draft: ApplicationDraft): ApplicationErrors {
  const errors: ApplicationErrors = {};
  if (!draft.venueName.trim()) errors.venueName = 'Add the venue name.';
  if (!draft.place) errors.place = 'Tap your building on the map.';
  if (!draft.role) errors.role = 'Pick your role.';
  const digits = phoneDigits(draft.phone);
  if (!draft.phone.trim()) errors.phone = 'Add a phone number.';
  else if (digits === null || digits.length < 6 || digits.length > 15) errors.phone = 'That does not look like a phone number.';
  if (draft.instagram.trim() && !instagramHandle(draft.instagram)) errors.instagram = 'Just the handle, e.g. @kula.club';
  const capacity = capacityOf(draft.capacity);
  if (capacity !== null && (!Number.isFinite(capacity) || capacity < 1 || capacity > 100_000)) {
    errors.capacity = 'A number of guests, e.g. 300.';
  }
  return errors;
}

const blankToNull = (value: string): string | null => (value.trim() ? value.trim() : null);

/** The request body. Only call with a draft `checkApplication` passed. */
export function toApplicationInput(draft: ApplicationDraft): HostApplicationInput {
  if (!draft.place || !draft.role) throw new Error('The form is not complete.');
  const capacity = capacityOf(draft.capacity);
  return {
    venueName: draft.venueName.trim(),
    latitude: draft.place.latitude,
    longitude: draft.place.longitude,
    address: blankToNull(draft.address),
    role: draft.role,
    phone: draft.phone.trim(),
    instagram: instagramHandle(draft.instagram),
    nights: blankToNull(draft.nights),
    capacity: capacity !== null && Number.isFinite(capacity) ? capacity : null,
    note: blankToNull(draft.note),
  };
}

/** A rejected application's answers, to start "Apply again" from. The building is looked up again on the map. */
export function draftFromApplication(application: HostApplication): ApplicationDraft {
  return {
    venueName: application.venueName ?? '',
    place: { latitude: application.latitude, longitude: application.longitude, ring: null },
    address: application.address ?? '',
    role: application.role ?? null,
    phone: application.phone ?? '',
    instagram: application.instagram ? `@${instagramHandle(application.instagram) ?? application.instagram}` : '',
    nights: application.nights ?? '',
    capacity: application.capacity ? String(application.capacity) : '',
    note: application.note ?? '',
  };
}

// ── the admin onboarding a host directly ──

export type OnboardDraft = { venueName: string; place: PickedPlace | null; address: string };
export type OnboardErrors = Partial<Record<'user' | 'venueName' | 'place' | 'address', string>>;

/** The server needs a name, a place and a street address (SetVenueProfileRequest). */
export function checkOnboard(draft: OnboardDraft, userPicked: boolean): OnboardErrors {
  const errors: OnboardErrors = {};
  if (!userPicked) errors.user = 'Pick the person who runs it.';
  if (!draft.venueName.trim()) errors.venueName = 'Add the venue name.';
  if (!draft.place) errors.place = 'Tap the building on the map.';
  if (!draft.address.trim()) errors.address = 'Add the street address.';
  return errors;
}

export function toOnboardInput(draft: OnboardDraft): OnboardHostInput {
  if (!draft.place) throw new Error('The form is not complete.');
  return {
    venueName: draft.venueName.trim(),
    address: draft.address.trim(),
    latitude: draft.place.latitude,
    longitude: draft.place.longitude,
  };
}

// ── the row on Me ──

export type HostRowState = 'apply' | 'pending' | 'rejected' | 'host';

/**
 * What the hosting row on Me shows. A Host or Admin switches to the host side; a door login (a
 * username account a host made) switches too, and lands on the scanner. Everyone else applies, or
 * sees their application. `undefined`: the application is still loading (no row yet).
 */
export function hostRowState(
  roles: readonly string[],
  application: Pick<HostApplication, 'status'> | null | undefined,
): HostRowState | null {
  if (roles.includes('Host') || roles.includes('Admin') || roles.includes('Door')) return 'host';
  if (application === undefined) return null;
  if (application?.status === 'pending') return 'pending';
  if (application?.status === 'rejected') return 'rejected';
  // Approved but the role has not reached this account yet: it shows on the next read of the profile.
  if (application?.status === 'approved') return 'host';
  return 'apply';
}

export const HOST_ROW_COPY: Record<HostRowState, { label: string; detail: string | null }> = {
  apply: { label: 'Host on FindMyParty', detail: 'Run a venue? Put it on the map.' },
  pending: { label: 'Application in review', detail: "We'll email you" },
  rejected: { label: 'Application not approved', detail: 'See why, or apply again' },
  host: { label: 'Switch to host', detail: null },
};

/** Whether the session token is behind the account: the account has a host role the token does not carry. */
export function tokenMissesHostRole(tokenRoles: readonly string[] | null | undefined, accountRoles: readonly string[]): boolean {
  const hostRoles = ['Host', 'Admin'];
  const account = accountRoles.some((role) => hostRoles.includes(role));
  const token = (tokenRoles ?? []).some((role) => hostRoles.includes(role));
  return account && !token;
}

// ── the admin cards ──

/** "40 m", "1.2 km". */
export function distanceText(metres: number): string {
  if (!Number.isFinite(metres) || metres < 0) return '';
  if (metres < 1000) return `${Math.round(metres)} m`;
  return `${(metres / 1000).toFixed(1)} km`;
}

/** "Fri, Sat, about 300 guests": when and how big, as the applicant gave them. Null when neither was given. */
export function applicantFacts(application: Pick<HostApplication, 'nights' | 'capacity'>): string | null {
  const parts: string[] = [];
  if (application.nights) parts.push(application.nights);
  if (application.capacity) parts.push(`about ${application.capacity} guests`);
  return parts.length ? parts.join(', ') : null;
}

/** "Kula, DJ Proximus" from a line-up, or null. */
export function lineupSummary(party: { lineupText?: string | null; acts?: readonly { name: string }[] | null }): string | null {
  if (party.lineupText?.trim()) return party.lineupText.trim();
  const names = (party.acts ?? []).map((act) => act.name.trim()).filter(Boolean);
  return names.length ? names.join(', ') : null;
}

// ── a host's party waiting for review ──

/** True for a party an admin still has to approve. Read loosely: the server may write `InReview` or `inReview`. */
export function isInReview(status: HostPartyStatusName | string | null | undefined): boolean {
  return typeof status === 'string' && status.toLowerCase() === 'inreview';
}

export const SENT_FOR_REVIEW = {
  title: 'Sent for review',
  body: "Usually within a day. We'll let you know.",
} as const;
