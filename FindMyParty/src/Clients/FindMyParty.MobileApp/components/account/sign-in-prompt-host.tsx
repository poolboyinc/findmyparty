import { useEffect, useRef, useState } from 'react';
import { useSegments } from 'expo-router';
import { SignInSheet, type SignInSheetRef } from '@/components/ui/sign-in-sheet';
import { DEFAULT_SIGN_IN_REASON, onSignInAsked } from '@/services/signInPrompt';

/**
 * Mounted once in app/_layout.tsx, inside the sheet provider. Shows "Sign in first" whenever something
 * that needs an account is tried signed out (`askToSignIn()` in services/signInPrompt.ts).
 * The host side has its own sign-in (components/host/use-host-gate.ts), so nothing shows there.
 */
export function SignInPromptHost() {
  const sheet = useRef<SignInSheetRef>(null);
  const [reason, setReason] = useState(DEFAULT_SIGN_IN_REASON);
  const segments = useSegments();
  const root = useRef<string | undefined>(segments[0]);
  root.current = segments[0];

  useEffect(
    () =>
      onSignInAsked((next) => {
        if (root.current === 'admin') return;
        setReason(next);
        sheet.current?.present();
      }),
    [],
  );

  return <SignInSheet ref={sheet} reason={reason} />;
}
