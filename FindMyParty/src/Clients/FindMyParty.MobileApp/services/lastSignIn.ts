import AsyncStorage from '@react-native-async-storage/async-storage';

// Which sign-in the phone used last: a door login (username + password on "Door staff sign in") or a normal
// account (welcome screen: email, Apple, Google). When a session ends inside the host area, the app sends the
// person back to the sign-in they actually use. Kept outside `@findmyparty/door/*` so signing out keeps it.

const KEY = '@findmyparty/last-sign-in';

export type SignInKind = 'door' | 'account';

export async function rememberSignIn(kind: SignInKind): Promise<void> {
  await AsyncStorage.setItem(KEY, kind).catch(() => {});
}

/** Where to sign in again from the host area: the door sign-in only for door logins. */
export async function hostSignInRoute(): Promise<'/admin/login' | '/onboarding'> {
  const kind = await AsyncStorage.getItem(KEY).catch(() => null);
  return kind === 'door' ? '/admin/login' : '/onboarding';
}
