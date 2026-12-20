import { useCallback, useRef, useState } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet, Text, View } from 'react-native';
import Animated, { FadeIn, ZoomIn } from 'react-native-reanimated';
import * as Haptics from 'expo-haptics';
import { router } from 'expo-router';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { ChoiceRow } from '@/components/admin/choice-row';
import { FormField, FormTextArea } from '@/components/admin/form-field';
import { springs, useReducedMotion } from '@/components/afterglow/motion';
import { Failed, Loading } from '@/components/afterglow/state';
import { Display } from '@/components/afterglow/text';
import type { LngLat } from '@/components/city/constants';
import {
  APPLICATION_ROLES,
  EMPTY_DRAFT,
  LIMITS,
  checkApplication,
  draftFromApplication,
  toApplicationInput,
  type ApplicationDraft,
  type ApplicationErrors,
} from '@/components/host/host-application';
import { FieldLabel, VenuePlaceFields } from '@/components/host/venue-place-fields';
import { AuthHeader } from '@/components/ui/auth-header';
import { Icon } from '@/components/ui/icon';
import { PrimaryButton } from '@/components/ui/primary-button';
import { routes } from '@/constants/routes';
import { useApplyToHost, useMyHostApplication } from '@/hooks/hostApplications';
import { useHomeCity } from '@/hooks/useHomeCity';
import { ApiError } from '@/services/api';
import { cityDate } from '@/services/cityTime';
import { errorText } from '@/services/errorText';
import { colors, layout, radii, spacing, typography } from '@/theme';
import type { HostApplication, HostApplicationRole } from '@/types/api';

/**
 * Hosting on FindMyParty (opened from Me or the welcome, always signed in). With no application it is
 * the form; with one it shows where it stands: in review, or not approved with the reason and "Apply
 * again" (which starts from the last answers). After sending, a short thanks.
 */
export default function HostApplyScreen() {
  const mine = useMyHostApplication();
  // Set by "Apply again": the form, starting from these answers.
  const [again, setAgain] = useState<ApplicationDraft | null>(null);
  const [sent, setSent] = useState(false);

  if (sent) return <Sent />;
  if (again) return <ApplyForm initial={again} onSent={() => setSent(true)} />;

  if (mine.data === undefined) {
    return (
      <Shell title="Host on FindMyParty">
        {mine.isError ? <Failed error={mine.error} onRetry={() => mine.refetch()} /> : <Loading />}
      </Shell>
    );
  }
  if (mine.data === null) return <ApplyForm initial={EMPTY_DRAFT} onSent={() => setSent(true)} />;
  return <Status application={mine.data} onApplyAgain={() => setAgain(draftFromApplication(mine.data!))} />;
}

/** The header and a plain body, for the states that are not the form. */
function Shell({ title, children }: { title: string; children: React.ReactNode }) {
  const insets = useSafeAreaInsets();
  return (
    <View style={styles.root}>
      <AuthHeader title={title} />
      <ScrollView contentContainerStyle={[styles.content, { paddingBottom: insets.bottom + spacing.xl }]} showsVerticalScrollIndicator={false}>
        {children}
      </ScrollView>
    </View>
  );
}

function Status({ application, onApplyAgain }: { application: HostApplication; onApplyAgain: () => void }) {
  const sentOn = cityDate(application.createdAt);

  if (application.status === 'approved') {
    return (
      <Shell title="Your application">
        <View style={styles.card}>
          <Text style={styles.cardTitle}>{"You're a host"}</Text>
          <Text style={styles.cardBody}>{application.venueName} is on FindMyParty. Set it up on the host side.</Text>
        </View>
        <View style={styles.after}>
          <PrimaryButton label="Switch to host" onPress={() => router.push(routes.admin)} />
        </View>
      </Shell>
    );
  }

  if (application.status === 'rejected') {
    return (
      <Shell title="Your application">
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Not approved</Text>
          <Text style={styles.cardBody}>{application.venueName}</Text>
          {application.rejectReason ? <Text style={styles.reason}>{application.rejectReason}</Text> : null}
        </View>
        <Text style={styles.note}>Fix what is missing and send it again.</Text>
        <View style={styles.after}>
          <PrimaryButton label="Apply again" onPress={onApplyAgain} />
        </View>
      </Shell>
    );
  }

  return (
    <Shell title="Your application">
      <View style={styles.card}>
        <Text style={styles.cardTitle}>In review</Text>
        <Text style={styles.cardBody}>{application.venueName}</Text>
        {sentOn ? <Text style={styles.cardFaint}>Sent {sentOn}</Text> : null}
      </View>
      <Text style={styles.note}>{"Usually within 2 days. We'll email you."}</Text>
    </Shell>
  );
}

function Sent() {
  const insets = useSafeAreaInsets();
  const reduceMotion = useReducedMotion();
  return (
    <View style={[styles.root, styles.sent, { paddingTop: insets.top, paddingBottom: insets.bottom + spacing.xl }]}>
      <View style={styles.sentMiddle}>
        <Animated.View
          entering={reduceMotion ? FadeIn.duration(200) : ZoomIn.springify().damping(springs.arrive.damping).stiffness(springs.arrive.stiffness)}
          style={styles.sentMark}
        >
          <Icon sfSymbol="checkmark" ionicon="checkmark" size={30} color={colors.ink} />
        </Animated.View>
        <Display size="md" accessibilityRole="header" style={styles.sentTitle}>
          {"Thanks, we're reviewing it"}
        </Display>
        <Text style={styles.sentBody}>{"Usually within 2 days. We'll email you."}</Text>
      </View>
      <PrimaryButton label="Done" onPress={() => (router.canGoBack() ? router.back() : router.replace('/(tabs)'))} />
    </View>
  );
}

type FormProps = {
  initial: ApplicationDraft;
  onSent: () => void;
};

function ApplyForm({ initial, onSent }: FormProps) {
  const insets = useSafeAreaInsets();
  const { city } = useHomeCity();
  const apply = useApplyToHost();
  const scrollRef = useRef<ScrollView>(null);
  const [draft, setDraft] = useState<ApplicationDraft>(initial);
  const [errors, setErrors] = useState<ApplicationErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);

  const center: LngLat | null = city ? [city.longitude, city.latitude] : null;

  /** Changes one field and clears its error. */
  const set = useCallback(<K extends keyof ApplicationDraft>(key: K, value: ApplicationDraft[K]) => {
    setDraft((current) => ({ ...current, [key]: value }));
    setErrors((current) => {
      const errorKey = key as keyof ApplicationErrors;
      if (!current[errorKey]) return current;
      const { [errorKey]: _gone, ...rest } = current;
      return rest;
    });
  }, []);
  const setPlace = useCallback((place: ApplicationDraft['place']) => set('place', place), [set]);

  const submit = () => {
    if (apply.isPending) return;
    setServerError(null);
    const found = checkApplication(draft);
    setErrors(found);
    if (Object.keys(found).length > 0) {
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
      // The first problems are at the top: the name and the map.
      if (found.venueName || found.place) scrollRef.current?.scrollTo({ y: 0, animated: true });
      return;
    }
    apply.mutate(toApplicationInput(draft), {
      onSuccess: () => {
        Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
        onSent();
      },
      onError: (error) => {
        Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
        if (error instanceof ApiError && error.code === 'name_not_allowed') {
          setErrors({ venueName: errorText(error) });
          scrollRef.current?.scrollTo({ y: 0, animated: true });
        } else {
          setServerError(errorText(error));
        }
      },
    });
  };

  return (
    <View style={styles.root}>
      <AuthHeader title="Host on FindMyParty" disabled={apply.isPending} />
      <KeyboardAvoidingView style={styles.fill} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
        <ScrollView
          ref={scrollRef}
          contentContainerStyle={[styles.content, styles.form, { paddingBottom: insets.bottom + spacing.xl }]}
          keyboardShouldPersistTaps="handled"
          keyboardDismissMode="interactive"
          showsVerticalScrollIndicator={false}
        >
          <Text style={styles.lead}>Tell us about your venue. We check every one before it goes on the map.</Text>

          <VenuePlaceFields
            venueName={draft.venueName}
            onVenueName={(value) => set('venueName', value)}
            place={draft.place}
            onPlace={setPlace}
            address={draft.address}
            onAddress={(value) => set('address', value)}
            center={center}
            errors={errors}
            addressOptional
          />

          <View style={styles.group}>
            <FieldLabel>Your role</FieldLabel>
            <ChoiceRow<HostApplicationRole | null>
              label="Your role"
              options={APPLICATION_ROLES}
              value={draft.role}
              onChange={(role) => set('role', role)}
            />
            {errors.role ? (
              <Animated.Text entering={FadeIn.duration(200)} style={styles.fieldError} accessibilityLiveRegion="polite">
                {errors.role}
              </Animated.Text>
            ) : null}
          </View>

          <FormField
            label="Phone"
            value={draft.phone}
            onChangeText={(value) => set('phone', value)}
            error={errors.phone}
            maxLength={LIMITS.phone}
            keyboardType="phone-pad"
            textContentType="telephoneNumber"
            autoComplete="tel"
            placeholder="+382 67 123 456"
            helper="Only we see it, to check the venue with you."
          />
          <FormField
            label="Instagram (optional)"
            value={draft.instagram}
            onChangeText={(value) => set('instagram', value)}
            error={errors.instagram}
            maxLength={LIMITS.instagram + 1}
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="@yourvenue"
          />
          <FormField
            label="Nights you run (optional)"
            value={draft.nights}
            onChangeText={(value) => set('nights', value)}
            maxLength={LIMITS.nights}
            placeholder="e.g. Fri, Sat"
          />
          <FormField
            label="Rough capacity (optional)"
            value={draft.capacity}
            onChangeText={(value) => set('capacity', value.replace(/[^\d]/g, ''))}
            error={errors.capacity}
            maxLength={LIMITS.capacity}
            keyboardType="number-pad"
            placeholder="e.g. 300"
          />
          <FormTextArea
            label="Anything else (optional)"
            value={draft.note}
            onChangeText={(value) => set('note', value)}
            maxLength={LIMITS.note}
            placeholder="Your sound, your crowd, links"
          />

          {serverError ? (
            <Animated.Text entering={FadeIn.duration(200)} style={styles.serverError} accessibilityRole="alert" accessibilityLiveRegion="polite">
              {serverError}
            </Animated.Text>
          ) : null}
          <PrimaryButton label="Send application" onPress={submit} loading={apply.isPending} disabled={apply.isPending} />
        </ScrollView>
      </KeyboardAvoidingView>
    </View>
  );
}

const MARK = 64;

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.bg,
  },
  fill: {
    flex: 1,
  },
  content: {
    flexGrow: 1,
    paddingHorizontal: layout.screenMargin,
    paddingTop: spacing.sm,
  },
  form: {
    gap: spacing.lg,
  },
  lead: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  group: {
    gap: spacing.xs,
  },
  fieldError: {
    ...typography.footnote,
    color: colors.danger,
    paddingHorizontal: spacing.xs,
  },
  serverError: {
    ...typography.footnote,
    color: colors.danger,
    paddingHorizontal: spacing.xs,
  },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radii.card,
    padding: spacing.base,
    gap: spacing.xs,
  },
  cardTitle: {
    ...typography.headline,
    color: colors.label,
  },
  cardBody: {
    ...typography.subheadline,
    color: colors.labelSecondary,
  },
  cardFaint: {
    ...typography.footnote,
    color: colors.labelTertiary,
  },
  reason: {
    ...typography.body,
    color: colors.label,
    marginTop: spacing.sm,
  },
  note: {
    ...typography.footnote,
    color: colors.labelSecondary,
    marginTop: spacing.md,
    paddingHorizontal: spacing.xs,
  },
  after: {
    marginTop: spacing.xl,
  },
  sent: {
    paddingHorizontal: layout.screenMargin,
  },
  sentMiddle: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    gap: spacing.md,
  },
  sentMark: {
    width: MARK,
    height: MARK,
    borderRadius: radii.card,
    backgroundColor: colors.earned,
    alignItems: 'center',
    justifyContent: 'center',
    marginBottom: spacing.sm,
  },
  sentTitle: {
    textAlign: 'center',
  },
  sentBody: {
    ...typography.body,
    color: colors.labelSecondary,
    textAlign: 'center',
  },
});
