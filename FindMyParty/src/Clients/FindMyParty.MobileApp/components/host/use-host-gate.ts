import { useEffect, useState } from 'react';
import { useMe } from '@/hooks/queries';
import { authService } from '@/services/authService';
import { hostAccessOf } from './host-access';

/**
 * Whether this screen may draw: a Host or Admin (and, with `allowDoor`, a door login). False until the role
 * is confirmed, so a screen can hold its first paint (and its host requests) until then. Sending anyone
 * else away is the host layout's job (app/admin/_layout.tsx); this only holds the screen. Roles come from
 * the session token, so this works with no signal.
 */
export function useHostGate({ allowDoor = false }: { allowDoor?: boolean } = {}): boolean {
  const [allowed, setAllowed] = useState(false);
  // Read the token again when the session is renewed (a host approved since signing in gets the role then).
  const renewedAt = useMe().dataUpdatedAt;

  useEffect(() => {
    let cancelled = false;
    authService
      .getUserInfo()
      .catch(() => null)
      .then((info) => {
        if (cancelled) return;
        const access = hostAccessOf(info ? (info.roles ?? []) : null);
        setAllowed(access === 'host' || (allowDoor && access === 'door'));
      });
    return () => {
      cancelled = true;
    };
  }, [allowDoor, renewedAt]);

  return allowed;
}
