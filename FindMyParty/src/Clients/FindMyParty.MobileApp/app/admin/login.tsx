import { useRef, useState } from 'react';
import { Alert, Pressable, StyleSheet, Text, type TextInput } from 'react-native';
import { router } from 'expo-router';
import * as Haptics from 'expo-haptics';
import { AuthStage } from '@/components/account/auth-stage';
import { PasswordToggle } from '@/components/account/password-toggle';
import { FlatButton } from '@/components/account/provider-button';
import { AuthField } from '@/components/ui/auth-field';
import { loginDetailed } from '@/services/authActions';
import { loginErrorText } from '@/services/authErrorText';
import { authService, doorScansWaiting } from '@/services/authService';
import { rememberSignIn } from '@/services/lastSignIn';
import { queryClient } from '@/services/queryClient';
import { colors, layout, typography } from '@/theme';

// Door staff sign in with the username and password their venue made for them (Venue → Door staff).
// Same stage as the guest log in, so it reads as one product. Hosts and admins use their normal account;
// if one signs in here anyway, they are let into the host area rather than turned away.

export default function AdminLoginScreen() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [loading, setLoading] = useState(false);
  const [submitAttempted, setSubmitAttempted] = useState(false);
  const [passwordVisible, setPasswordVisible] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [roleNotice, setRoleNotice] = useState<string | null>(null);
  const passwordRef = useRef<TextInput>(null);

  const identifierError = submitAttempted && email.trim().length === 0 ? 'Enter your username.' : null;
  const passwordError = submitAttempted && password.length === 0 ? 'Enter your password.' : null;

  const formValid = email.trim().length > 0 && password.length > 0;

  const handleLogin = async () => {
    setSubmitAttempted(true);
    setFormError(null);
    setRoleNotice(null);
    if (!formValid) return;
    // Scans an earlier door login made offline and never sent are replaced by this account's queue. Say so first.
    const waiting = await doorScansWaiting();
    if (waiting > 0) {
      const goOn = await new Promise<boolean>((resolve) =>
        Alert.alert(
          `${waiting === 1 ? '1 offline scan' : `${waiting} offline scans`} not sent yet`,
          'They belong to the last door login on this phone. Signing in with another account deletes them. Sign in with that login and wait for signal to send them.',
          [
            { text: 'Cancel', style: 'cancel', onPress: () => resolve(false) },
            { text: 'Sign in anyway', style: 'destructive', onPress: () => resolve(true) },
          ],
          { cancelable: true, onDismiss: () => resolve(false) },
        ),
      );
      if (!goOn) return;
    }
    setLoading(true);
    try {
      try {
        await loginDetailed(email.trim(), password);
      } catch (error) {
        // A wrong password says so; a locked account, too many tries, no signal or a server fault keep their own sentence.
        setFormError(loginErrorText(error));
        Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
        return;
      }
      const userInfo = await authService.getUserInfo();
      const roles = userInfo?.roles ?? [];
      const host = roles.includes('Host') || roles.includes('Admin');
      if (host || roles.includes('Door')) {
        await rememberSignIn(host ? 'account' : 'door');
        // A new session: nothing loaded for whoever was signed in before may be shown.
        queryClient.clear();
        Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
        // A door login gets the scanner and nothing else.
        router.replace(host ? '/admin' : '/admin/scan');
      } else {
        await authService.logout();
        setRoleNotice("This isn't a door login. Log in from the welcome screen instead.");
        Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
      }
    } catch {
      setFormError('Something went wrong. Check your connection and try again.');
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
    } finally {
      setLoading(false);
    }
  };

  return (
    <AuthStage
      kicker="Door staff"
      title="Work the door."
      subtitle="Sign in with the username and password your venue gave you."
      busy={loading}
      footer={
        <>
          <Text style={styles.footerText}>Run the venue?</Text>
          <Pressable
            onPress={() => router.replace('/login')}
            disabled={loading}
            hitSlop={layout.hitSlop}
            accessibilityRole="link"
            accessibilityLabel="Log in with your account"
          >
            <Text style={styles.link}>Log in with your account</Text>
          </Pressable>
        </>
      }
    >
      <AuthField
        placeholder="Username"
        value={email}
        onChangeText={setEmail}
        autoCapitalize="none"
        autoCorrect={false}
        textContentType="username"
        autoComplete="username"
        returnKeyType="next"
        onSubmitEditing={() => passwordRef.current?.focus()}
        accessibilityLabel="Username"
        error={identifierError}
        editable={!loading}
      />
      <AuthField
        ref={passwordRef}
        placeholder="Password"
        value={password}
        onChangeText={setPassword}
        secureTextEntry={!passwordVisible}
        autoCapitalize="none"
        autoCorrect={false}
        textContentType="password"
        autoComplete="current-password"
        returnKeyType="done"
        onSubmitEditing={handleLogin}
        accessibilityLabel="Password"
        error={passwordError}
        editable={!loading}
        trailingSlot={<PasswordToggle visible={passwordVisible} onToggle={() => setPasswordVisible((v) => !v)} disabled={loading} />}
      />

      {formError || roleNotice ? (
        <Text style={styles.formError} accessibilityRole="alert" accessibilityLiveRegion="polite">
          {formError ?? roleNotice}
        </Text>
      ) : null}

      <FlatButton tone="action" label="Sign in" onPress={handleLogin} loading={loading} accessibilityHint="Opens the door scanner" />
    </AuthStage>
  );
}

const styles = StyleSheet.create({
  formError: {
    ...typography.subheadline,
    color: colors.danger,
  },
  footerText: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  link: {
    ...typography.subheadline,
    fontWeight: '600',
    color: colors.tint,
  },
});
