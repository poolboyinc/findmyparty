import { useRef, useState } from 'react';
import {
  Alert,
  Image,
  KeyboardAvoidingView,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from 'react-native';
import { router } from 'expo-router';
import { Ionicons } from '@expo/vector-icons';
import * as Haptics from 'expo-haptics';
import { HostHeader } from '@/components/host/host-header';
import { AuthField } from '@/components/ui/auth-field';
import { PrimaryButton } from '@/components/ui/primary-button';
import { loginDetailed } from '@/services/authActions';
import { loginErrorText } from '@/services/authErrorText';
import { authService, doorScansWaiting } from '@/services/authService';
import { rememberSignIn } from '@/services/lastSignIn';
import { queryClient } from '@/services/queryClient';
import { colors, layout, radii, spacing, typography, weights } from '@/theme';

// Single fixed logo size — intentionally smaller than the welcome screen's
// hero logo because the header's "Door staff sign in" title already says where this
// is. No wordmark is rendered beneath the mark.
const LOGO_SIZE = 104;

export default function AdminLoginScreen() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [loading, setLoading] = useState(false);
  const [submitAttempted, setSubmitAttempted] = useState(false);
  const [passwordVisible, setPasswordVisible] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [roleNotice, setRoleNotice] = useState<string | null>(null);
  const passwordRef = useRef<TextInput>(null);

  const identifierError =
    submitAttempted && email.trim().length === 0
      ? 'Enter your email or username'
      : null;

  const passwordError =
    submitAttempted && password.length === 0 ? 'Password is required.' : null;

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
        setRoleNotice(
          "This isn't a door login. Log in from the welcome screen instead.",
        );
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
    <View style={styles.root}>
      <HostHeader title="Door staff sign in" disabled={loading} />

      <KeyboardAvoidingView
        style={{ flex: 1 }}
        behavior={Platform.OS === 'ios' ? 'padding' : undefined}
      >
        <ScrollView
          contentContainerStyle={styles.scroll}
          keyboardShouldPersistTaps="handled"
          showsVerticalScrollIndicator={false}
        >
          <View style={styles.logoBlock}>
            <Image
              source={require('@/assets/images/fmp_logo.png')}
              style={styles.logo}
              resizeMode="contain"
              accessibilityIgnoresInvertColors
              accessible={false}
            />
          </View>

          <View style={styles.form}>
            <AuthField
              placeholder="Email or username"
              value={email}
              onChangeText={setEmail}
              keyboardType="default"
              autoCapitalize="none"
              autoCorrect={false}
              textContentType="username"
              autoComplete="username"
              returnKeyType="next"
              onSubmitEditing={() => passwordRef.current?.focus()}
              accessibilityLabel="Email or username"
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
              trailingSlot={
                <Pressable
                  onPress={() => {
                    Haptics.selectionAsync();
                    setPasswordVisible((v) => !v);
                  }}
                  disabled={loading}
                  hitSlop={layout.hitSlop}
                  accessibilityRole="button"
                  accessibilityLabel={passwordVisible ? 'Hide password' : 'Show password'}
                >
                  <Ionicons
                    name={passwordVisible ? 'eye-off-outline' : 'eye-outline'}
                    size={20}
                    color={colors.labelSecondary}
                  />
                </Pressable>
              }
            />

            {formError ? (
              <Text style={styles.formError} accessibilityLiveRegion="polite">
                {formError}
              </Text>
            ) : null}

            {roleNotice ? (
              <View style={styles.roleNotice} accessibilityLiveRegion="polite">
                <Ionicons
                  name="information-circle-outline"
                  size={20}
                  color={colors.labelSecondary}
                />
                <Text style={styles.roleNoticeText}>{roleNotice}</Text>
              </View>
            ) : null}

            <PrimaryButton
              label="Sign in"
              onPress={handleLogin}
              disabled={loading}
              loading={loading}
              accessibilityHint="Signs you in as a host or a door"
            />
          </View>
        </ScrollView>
      </KeyboardAvoidingView>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  scroll: {
    flexGrow: 1,
    paddingHorizontal: layout.screenMargin,
    paddingTop: spacing.lg,
    paddingBottom: spacing.xxl,
  },
  logoBlock: {
    alignItems: 'center',
    justifyContent: 'center',
    marginTop: spacing.sm,
    marginBottom: spacing.giant,
  },
  logo: {
    width: LOGO_SIZE,
    height: LOGO_SIZE,
  },
  form: {
    gap: spacing.base,
  },
  formError: {
    ...typography.footnote,
    color: colors.danger,
    textAlign: 'center',
  },
  roleNotice: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    gap: spacing.sm,
    backgroundColor: colors.surface,
    borderRadius: radii.field,
    paddingVertical: spacing.md,
    paddingHorizontal: spacing.base,
  },
  roleNoticeText: {
    ...typography.subheadline,
    color: colors.labelSecondary,
    fontWeight: weights.medium,
    flexShrink: 1,
  },
});
