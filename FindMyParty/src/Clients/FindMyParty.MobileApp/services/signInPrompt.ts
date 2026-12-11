import { authService } from './authService';

// Browsing needs no account (the map, Tonight, parties, venues). Doing something that is yours does:
// taking a pass, saving, following, reporting. Those ask to sign in here first; `SignInPromptHost`
// (components/account/sign-in-prompt-host.tsx, mounted once in app/_layout.tsx) shows the sheet.

type Listener = (reason: string) => void;

const listeners = new Set<Listener>();

/** Said under "Sign in first" when the caller does not say what needs the account. */
export const DEFAULT_SIGN_IN_REASON = 'You need an account to save parties, follow venues and take passes.';

/** Shows the sign-in sheet. `reason` is one short sentence about what needs the account. */
export function askToSignIn(reason: string = DEFAULT_SIGN_IN_REASON): void {
  for (const listener of listeners) listener(reason);
}

/** For the host only. Returns the function that stops listening. */
export function onSignInAsked(listener: Listener): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/**
 * Runs `action` when someone is signed in; otherwise asks them to sign in and does nothing.
 * Resolves with whether the action ran.
 */
export async function withAccount(action: () => void, reason?: string): Promise<boolean> {
  const signedIn = await authService.isAuthenticated().catch(() => false);
  if (!signedIn) {
    askToSignIn(reason);
    return false;
  }
  action();
  return true;
}
