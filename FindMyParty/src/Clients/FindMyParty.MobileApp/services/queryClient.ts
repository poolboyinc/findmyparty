import { MutationCache, QueryClient } from '@tanstack/react-query';
import { ApiError } from './api';
import { askToSignIn } from './signInPrompt';

/**
 * Shared cache for server data. Retries only when the phone had no connection.
 * A change that needs an account (a heart, a follow, a report) tried with no session asks to sign in,
 * wherever it was started; the request is never sent (services/api.ts).
 */
export const queryClient = new QueryClient({
  mutationCache: new MutationCache({
    onError: (error) => {
      if (error instanceof ApiError && error.kind === 'signed_out') askToSignIn();
    },
  }),
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      gcTime: 10 * 60_000,
      retry: (failureCount, error) => error instanceof ApiError && error.kind === 'offline' && failureCount < 2,
      refetchOnReconnect: true,
    },
    mutations: {
      retry: false,
    },
  },
});
