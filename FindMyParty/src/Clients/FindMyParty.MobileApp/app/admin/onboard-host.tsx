import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { ActivityIndicator, StyleSheet, Text, TextInput, View } from 'react-native';
import Animated, { FadeIn, LinearTransition } from 'react-native-reanimated';
import * as Haptics from 'expo-haptics';
import { router, type Href } from 'expo-router';
import { AdminScreen } from '@/components/admin/admin-screen';
import { PressableScale, useReducedMotion } from '@/components/afterglow/motion';
import { Empty, Loading } from '@/components/afterglow/state';
import type { LngLat } from '@/components/city/constants';
import { checkOnboard, toOnboardInput, type OnboardDraft, type OnboardErrors } from '@/components/host/host-application';
import { FieldLabel, VenuePlaceFields } from '@/components/host/venue-place-fields';
import { PrimaryButton } from '@/components/ui/primary-button';
import { useAdminUserSearch, useOnboardHost } from '@/hooks/hostApplications';
import { useMe } from '@/hooks/queries';
import { useHomeCity } from '@/hooks/useHomeCity';
import { ApiError } from '@/services/api';
import { errorText } from '@/services/errorText';
import { colors, layout, radii, spacing, typography, weights } from '@/theme';
import type { AdminUser } from '@/types/api';

/** Wait this long after the last key before asking the server. */
const DEBOUNCE_MS = 300;
/** Results shown under the search: the closest few. */
const RESULTS_SHOWN = 6;

const isHost = (user: AdminUser) => user.roles.includes('Host');

/**
 * "Onboard a host", for the platform admin (from Platform review): find the person, then their venue's
 * name, building and address. They become a host with that venue at once, no application needed. The
 * venue's city is the one nearest the building (the server works it out).
 */
export default function OnboardHostScreen() {
  const me = useMe();
  const isAdmin = me.data?.roles?.includes('Admin') ?? false;

  let content: ReactNode;
  if (me.isLoading) content = <Loading />;
  else if (!isAdmin) content = <Empty title="For the platform admin" body="Only the platform admin can make someone a host." />;
  else content = <OnboardForm />;

  return <AdminScreen title="Onboard a host">{content}</AdminScreen>;
}

function OnboardForm() {
  const { city } = useHomeCity();
  const onboard = useOnboardHost();
  const [user, setUser] = useState<AdminUser | null>(null);
  const [draft, setDraft] = useState<OnboardDraft>({ venueName: '', place: null, address: '' });
  const [errors, setErrors] = useState<OnboardErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);

  const center: LngLat | null = city ? [city.longitude, city.latitude] : null;

  const set = useCallback(<K extends keyof OnboardDraft>(key: K, value: OnboardDraft[K]) => {
    setDraft((current) => ({ ...current, [key]: value }));
    setErrors((current) => ({ ...current, [key]: undefined }));
  }, []);
  const setPlace = useCallback((place: OnboardDraft['place']) => set('place', place), [set]);

  const pick = (next: AdminUser | null) => {
    setUser(next);
    setErrors((current) => ({ ...current, user: undefined }));
  };

  const submit = () => {
    if (onboard.isPending) return;
    setServerError(null);
    const found = checkOnboard(draft, !!user);
    setErrors(found);
    if (!user || Object.values(found).some(Boolean)) {
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
      return;
    }
    const venue = toOnboardInput(draft);
    onboard.mutate(
      { userId: user.userId, venue },
      {
        onSuccess: () => {
          Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
          // Back to Platform review, which says it worked.
          router.dismissTo({ pathname: '/admin/review', params: { onboarded: `${venue.venueName}, @${user.handle}` } } as Href);
        },
        onError: (error) => {
          Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
          // A plain 409 here means the person already hosts a venue.
          setServerError(
            error instanceof ApiError && error.kind === 'conflict' && !error.code ? `@${user.handle} already hosts a venue.` : errorText(error),
          );
        },
      },
    );
  };

  return (
    <View style={styles.form}>
      <View style={styles.group}>
        <FieldLabel>Who runs it</FieldLabel>
        {user ? <PickedUser user={user} onChange={() => pick(null)} /> : <UserSearch onPick={pick} />}
        {errors.user ? (
          <Animated.Text entering={FadeIn.duration(200)} style={styles.fieldError} accessibilityLiveRegion="polite">
            {errors.user}
          </Animated.Text>
        ) : null}
      </View>

      <VenuePlaceFields
        venueName={draft.venueName}
        onVenueName={(value) => set('venueName', value)}
        place={draft.place}
        onPlace={setPlace}
        address={draft.address}
        onAddress={(value) => set('address', value)}
        center={center}
        errors={errors}
      />
      <Text style={styles.note}>The city is the one nearest the building.</Text>

      {serverError ? (
        <Animated.Text entering={FadeIn.duration(200)} style={styles.fieldError} accessibilityRole="alert" accessibilityLiveRegion="polite">
          {serverError}
        </Animated.Text>
      ) : null}
      <PrimaryButton label="Make host" onPress={submit} loading={onboard.isPending} disabled={onboard.isPending} />
    </View>
  );
}

function PickedUser({ user, onChange }: { user: AdminUser; onChange: () => void }) {
  return (
    <View style={styles.picked}>
      <View style={styles.personText}>
        <Text style={styles.personName} numberOfLines={1}>
          {user.displayName} <Text style={styles.handle}>@{user.handle}</Text>
        </Text>
        <Text style={styles.personLine} numberOfLines={1}>
          {user.email ?? 'No email'}
        </Text>
      </View>
      <PressableScale onPress={onChange} hitSlop={layout.hitSlop} style={styles.change} accessibilityRole="button" accessibilityLabel="Pick someone else">
        <Text style={styles.changeLabel}>Change</Text>
      </PressableScale>
    </View>
  );
}

/** Search by name, @handle or email; a tap picks the person. Someone who already hosts cannot be picked. */
function UserSearch({ onPick }: { onPick: (user: AdminUser) => void }) {
  const reduceMotion = useReducedMotion();
  const [input, setInput] = useState('');
  const [term, setTerm] = useState('');
  useEffect(() => {
    const timer = setTimeout(() => setTerm(input.trim().replace(/^@/, '')), DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [input]);
  const search = useAdminUserSearch(term);
  const tooShort = term.length < 2;
  const users = (search.data ?? []).slice(0, RESULTS_SHOWN);

  let results: ReactNode = null;
  if (tooShort) results = null;
  else if (search.isError && !search.data) results = <Text style={styles.searchNote}>{errorText(search.error)}</Text>;
  else if (!search.data) results = <ActivityIndicator style={styles.searching} color={colors.labelSecondary} />;
  else if (users.length === 0) results = <Text style={styles.searchNote}>Nobody by that name.</Text>;
  else
    results = (
      <Animated.View layout={reduceMotion ? undefined : LinearTransition.springify()} style={styles.results}>
        {users.map((user, index) => {
          const host = isHost(user);
          return (
            <View key={user.userId}>
              {index > 0 ? <View style={styles.divider} /> : null}
              <PressableScale
                onPress={() => onPick(user)}
                disabled={host}
                scaleTo={0.98}
                style={[styles.person, host && styles.personOff]}
                accessibilityRole="button"
                accessibilityLabel={`${user.displayName}, @${user.handle}${host ? ', already a host' : ''}`}
                accessibilityState={{ disabled: host }}
              >
                <View style={styles.personText}>
                  <Text style={styles.personName} numberOfLines={1}>
                    {user.displayName} <Text style={styles.handle}>@{user.handle}</Text>
                  </Text>
                  <Text style={styles.personLine} numberOfLines={1}>
                    {host ? 'Already a host' : (user.email ?? 'No email')}
                  </Text>
                </View>
              </PressableScale>
            </View>
          );
        })}
      </Animated.View>
    );

  return (
    <View style={styles.group}>
      <TextInput
        value={input}
        onChangeText={setInput}
        placeholder="Name, @handle or email"
        placeholderTextColor={colors.labelTertiary}
        style={styles.search}
        autoCapitalize="none"
        autoCorrect={false}
        returnKeyType="search"
        accessibilityLabel="Find the person"
      />
      {results}
    </View>
  );
}

const styles = StyleSheet.create({
  form: {
    gap: spacing.lg,
  },
  group: {
    gap: spacing.xs,
  },
  search: {
    ...typography.body,
    color: colors.label,
    backgroundColor: colors.surface,
    borderRadius: radii.field,
    minHeight: layout.fieldHeightTall,
    paddingHorizontal: spacing.base,
  },
  searching: {
    paddingVertical: spacing.md,
  },
  searchNote: {
    ...typography.footnote,
    color: colors.labelSecondary,
    paddingHorizontal: spacing.xs,
    paddingTop: spacing.xs,
  },
  results: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    overflow: 'hidden',
  },
  divider: {
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.separator,
    marginHorizontal: spacing.base,
  },
  person: {
    minHeight: layout.listItemHeightTall,
    justifyContent: 'center',
    paddingHorizontal: spacing.base,
    paddingVertical: spacing.sm,
  },
  personOff: {
    opacity: 0.5,
  },
  personText: {
    flex: 1,
    gap: 2,
  },
  personName: {
    ...typography.body,
    fontWeight: weights.semibold,
    color: colors.label,
  },
  handle: {
    fontWeight: weights.regular,
    color: colors.labelSecondary,
  },
  personLine: {
    ...typography.footnote,
    color: colors.labelSecondary,
  },
  picked: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: spacing.md,
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    paddingHorizontal: spacing.base,
    paddingVertical: spacing.md,
  },
  change: {
    backgroundColor: colors.surfaceElevated,
    borderRadius: radii.button,
    paddingHorizontal: spacing.md,
    paddingVertical: spacing.sm,
  },
  changeLabel: {
    ...typography.subheadline,
    fontWeight: weights.semibold,
    color: colors.label,
  },
  note: {
    ...typography.footnote,
    color: colors.labelSecondary,
    paddingHorizontal: spacing.xs,
    marginTop: -spacing.sm,
  },
  fieldError: {
    ...typography.footnote,
    color: colors.danger,
    paddingHorizontal: spacing.xs,
  },
});
