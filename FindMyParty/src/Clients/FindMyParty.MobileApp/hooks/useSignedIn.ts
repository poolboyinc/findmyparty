import { useCallback, useState } from 'react';
import { useFocusEffect } from 'expo-router';
import { authService } from '@/services/authService';

/**
 * Whether someone is signed in on this phone: null until the session has been read, then true or false.
 * Read again each time the screen comes into focus, so a tab shows the right thing after signing in or out.
 * Screens that are only yours (Pass, Glow, Me, Friends) show `SignInWall` on false, and mount nothing
 * that asks the server for the account.
 */
export function useSignedIn(): boolean | null {
  const [signedIn, setSignedIn] = useState<boolean | null>(null);

  useFocusEffect(
    useCallback(() => {
      let cancelled = false;
      authService
        .isAuthenticated()
        .catch(() => false)
        .then((value) => {
          if (!cancelled) setSignedIn(value);
        });
      return () => {
        cancelled = true;
      };
    }, []),
  );

  return signedIn;
}
