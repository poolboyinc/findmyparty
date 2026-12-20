// Server data for hosting: applying, the admin's review of applications and of new hosts' parties, and the
// admin onboarding a host directly. Kept out of queries.ts so that file stays readable; same rules as there
// (errors are `ApiError`s, mutations invalidate what they change).
import { useEffect, useRef } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { tokenMissesHostRole } from '@/components/host/host-application';
import { api } from '@/services/apiClient';
import { authService } from '@/services/authService';
import type {
  AdminHostApplication,
  AdminUser,
  HostApplication,
  HostApplicationInput,
  HostApplicationStatus,
  OnboardHostInput,
  ReviewParty,
} from '@/types/api';
import { keys, useMe } from './queries';

export const hostKeys = {
  myApplication: ['hostApplication', 'mine'] as const,
  adminApplications: ['admin', 'hostApplications'] as const,
  adminApplicationList: (status?: string) => ['admin', 'hostApplications', status] as const,
  adminUsers: ['admin', 'users'] as const,
  adminUserSearch: (q: string) => ['admin', 'users', q] as const,
  partyReview: ['admin', 'partyReview'] as const,
};

const seg = encodeURIComponent;

// ── the applicant ──

/** The signed-in user's application, or null when there is none (204). Pass `enabled: false` while signed out. */
export function useMyHostApplication({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: hostKeys.myApplication,
    queryFn: async () => (await api.request<HostApplication | undefined>('/api/host-applications/mine')) ?? null,
    enabled,
    // The answer comes from an admin on another phone: read it again whenever the app comes back.
    refetchOnWindowFocus: 'always',
  });
}

/** Sends the application. Fails with `already_host`, `application_pending`, `name_not_allowed` or a field reason. */
export function useApplyToHost() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: HostApplicationInput) =>
      api.request<HostApplication>('/api/host-applications', { method: 'POST', body: input }),
    onSuccess: (application) => {
      client.setQueryData(hostKeys.myApplication, application);
      return client.invalidateQueries({ queryKey: hostKeys.myApplication });
    },
  });
}

/**
 * Approval adds the Host role on the server, but the session token on this phone was issued before it and
 * the server checks host requests against the token. When the account (`Me.roles`) has a host role the token
 * lacks, the session is renewed once so the new token carries it. Only ever runs on the applicant's phone.
 */
export function useCatchUpHostRole(accountRoles: readonly string[] | undefined) {
  const client = useQueryClient();
  const me = useMe();
  const tried = useRef(false);
  const tokenRoles = me.data?.roles;
  const behind = !!accountRoles && me.isSuccess && tokenMissesHostRole(tokenRoles, accountRoles);

  useEffect(() => {
    if (!behind || tried.current) return;
    tried.current = true;
    void authService
      .refresh()
      .catch(() => false)
      .then((renewed) => {
        if (!renewed) return;
        client.invalidateQueries({ queryKey: keys.me });
        client.invalidateQueries({ queryKey: hostKeys.myApplication });
      });
  }, [behind, client]);
}

// ── the platform admin: applications ──

export function useAdminHostApplications(status: HostApplicationStatus = 'pending') {
  return useQuery({
    queryKey: hostKeys.adminApplicationList(status),
    queryFn: () => api.request<AdminHostApplication[]>(`/api/admin/host-applications?status=${seg(status)}`),
  });
}

/**
 * Approves an application: the applicant becomes a host. With `claimVenueId` their venue takes over that
 * demo venue (its building, its place on the map) instead of starting a new one. Fails with
 * `application_closed` when someone else already decided it.
 */
export function useApproveHostApplication() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: { id: string; claimVenueId?: string | null }) =>
      api.request<void>(`/api/admin/host-applications/${seg(input.id)}/approve`, {
        method: 'POST',
        body: input.claimVenueId ? { claimVenueId: input.claimVenueId } : {},
      }),
    onSettled: () => {
      // A new venue (or a demo venue with a new name) is on the map now.
      client.invalidateQueries({ queryKey: keys.venues });
      client.invalidateQueries({ queryKey: keys.parties });
      client.invalidateQueries({ queryKey: hostKeys.adminUsers });
      return client.invalidateQueries({ queryKey: hostKeys.adminApplications });
    },
  });
}

/** Turns an application down with a reason the applicant reads. */
export function useRejectHostApplication() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: { id: string; reason: string }) =>
      api.request<void>(`/api/admin/host-applications/${seg(input.id)}/reject`, {
        method: 'POST',
        body: { reason: input.reason },
      }),
    onSettled: () => client.invalidateQueries({ queryKey: hostKeys.adminApplications }),
  });
}

// ── the platform admin: onboarding a host directly ──

/** People by name, @handle or email. Asks the server from two characters on. */
export function useAdminUserSearch(q: string) {
  const term = q.trim();
  return useQuery({
    queryKey: hostKeys.adminUserSearch(term),
    queryFn: () => api.request<AdminUser[]>(`/api/admin/users?q=${seg(term)}`),
    enabled: term.length >= 2,
    placeholderData: (previous) => previous,
  });
}

/** Makes the user a host with this venue (`POST /api/hosts/{userId}`). */
export function useOnboardHost() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: { userId: string; venue: OnboardHostInput }) =>
      api.request<void>(`/api/hosts/${seg(input.userId)}`, { method: 'POST', body: input.venue }),
    onSuccess: () => {
      client.invalidateQueries({ queryKey: keys.venues });
      client.invalidateQueries({ queryKey: hostKeys.adminApplications });
      return client.invalidateQueries({ queryKey: hostKeys.adminUsers });
    },
  });
}

// ── the platform admin: new hosts' parties ──

/** Parties new hosts published that wait for review, soonest first. */
export function useAdminPartyReview() {
  return useQuery({
    queryKey: hostKeys.partyReview,
    queryFn: () => api.request<ReviewParty[]>('/api/admin/parties/review'),
  });
}

function partyReviewed(client: ReturnType<typeof useQueryClient>, partyId: string) {
  // An approved party goes live: the lists, the map and its page change.
  client.invalidateQueries({ queryKey: keys.parties });
  client.invalidateQueries({ queryKey: keys.party(partyId) });
  client.invalidateQueries({ queryKey: keys.venues });
  return client.invalidateQueries({ queryKey: hostKeys.partyReview });
}

export function useApprovePartyReview() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (partyId: string) => api.request<void>(`/api/admin/parties/${seg(partyId)}/approve`, { method: 'POST' }),
    onSettled: (_data, _error, partyId) => partyReviewed(client, partyId),
  });
}

/** Sends the party back to its host with a reason. */
export function useRejectPartyReview() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: { id: string; reason: string }) =>
      api.request<void>(`/api/admin/parties/${seg(input.id)}/reject`, { method: 'POST', body: { reason: input.reason } }),
    onSettled: (_data, _error, input) => partyReviewed(client, input.id),
  });
}
