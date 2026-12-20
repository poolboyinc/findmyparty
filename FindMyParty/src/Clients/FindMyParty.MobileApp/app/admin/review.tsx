import { useEffect, useState, type ReactNode } from 'react';
import { RefreshControl, StyleSheet, Text, View } from 'react-native';
import Animated, { FadeIn, FadeOut, LinearTransition } from 'react-native-reanimated';
import { router, useLocalSearchParams } from 'expo-router';
import { AdminScreen } from '@/components/admin/admin-screen';
import { ApplicationCard, PartyReviewCard } from '@/components/admin/host-review-cards';
import { useReducedMotion } from '@/components/afterglow/motion';
import { Empty, Failed, Loading } from '@/components/afterglow/state';
import { PlainRow } from '@/components/host/plain-row';
import { ReportCard, ReviewSignCard } from '@/components/signs/review-cards';
import { routes } from '@/constants/routes';
import { useAdminHostApplications, useAdminPartyReview } from '@/hooks/hostApplications';
import { useAdminReports, useAdminSigns, useMe } from '@/hooks/queries';
import { colors, layout, radii, spacing, typography } from '@/theme';

/**
 * "Platform review", for the platform admin only (reached from the Venue tab): venue applications,
 * new hosts' parties waiting before they go live, signs waiting for review, then open reports about
 * people. Each card is closed with its own buttons. "Onboard a host" makes someone a host directly.
 */
export default function ReviewScreen() {
  const me = useMe();
  const isAdmin = me.data?.roles?.includes('Admin') ?? false;

  let content: ReactNode;
  if (me.isLoading) content = <Loading />;
  else if (!isAdmin) content = <Empty title="For the platform admin" body="Only the platform admin can review venues, parties, signs and reports." />;
  else content = <ReviewLists />;

  return (
    <AdminScreen title="Platform review" keyboardAvoiding scroll={false}>
      {content}
    </AdminScreen>
  );
}

/** The part of a list below its heading: failed, loading, empty, or the cards. */
function listPart<T extends { id: string }>(
  query: { data: T[] | undefined; isError: boolean; error: unknown; refetch: () => unknown },
  empty: string,
  card: (item: T) => ReactNode,
  glide: ReturnType<typeof LinearTransition.springify> | undefined,
): ReactNode {
  if (!query.data && query.isError) return <Failed error={query.error} onRetry={() => query.refetch()} />;
  if (!query.data) return <Loading />;
  if (query.data.length === 0) return <Empty title={empty} />;
  return query.data.map((item) => (
    <Animated.View key={item.id} layout={glide}>
      {card(item)}
    </Animated.View>
  ));
}

/** How long "… is a host now" stays after onboarding someone. */
const DONE_SHOWN_MS = 4000;

/** The line that says an onboarding worked (`onboarded`: "Kula, @vule"), shown for a moment. */
function useOnboardedLine(): string | null {
  const { onboarded } = useLocalSearchParams<{ onboarded?: string }>();
  const [line, setLine] = useState<string | null>(null);
  useEffect(() => {
    if (!onboarded) return;
    setLine(`${onboarded} is a host now.`);
    router.setParams({ onboarded: undefined });
    const timer = setTimeout(() => setLine(null), DONE_SHOWN_MS);
    return () => clearTimeout(timer);
  }, [onboarded]);
  return line;
}

function ReviewLists() {
  const onboardedLine = useOnboardedLine();
  const applications = useAdminHostApplications('pending');
  const parties = useAdminPartyReview();
  const signs = useAdminSigns('pendingReview');
  const reports = useAdminReports('open');
  const reduceMotion = useReducedMotion();
  const [refreshing, setRefreshing] = useState(false);
  const glide = reduceMotion ? undefined : LinearTransition.springify();

  const refresh = async () => {
    setRefreshing(true);
    try {
      await Promise.all([applications.refetch(), parties.refetch(), signs.refetch(), reports.refetch()]);
    } finally {
      setRefreshing(false);
    }
  };

  const applicationPart = listPart(applications, 'No applications', (application) => <ApplicationCard application={application} />, glide);
  const partyPart = listPart(parties, 'No parties waiting', (party) => <PartyReviewCard party={party} />, glide);

  let signPart: ReactNode;
  if (!signs.data && signs.isError) signPart = <Failed error={signs.error} onRetry={() => signs.refetch()} />;
  else if (!signs.data) signPart = <Loading />;
  else if (signs.data.length === 0) signPart = <Empty title="Nothing to review" />;
  else
    signPart = signs.data.map((sign) => (
      <Animated.View key={sign.id} layout={glide}>
        <ReviewSignCard sign={sign} />
      </Animated.View>
    ));

  let reportPart: ReactNode;
  if (!reports.data && reports.isError) reportPart = <Failed error={reports.error} onRetry={() => reports.refetch()} />;
  else if (!reports.data) reportPart = <Loading />;
  else if (reports.data.length === 0) reportPart = <Empty title="No open reports" />;
  else
    reportPart = reports.data.map((report) => (
      <Animated.View key={report.id} layout={glide}>
        <ReportCard report={report} />
      </Animated.View>
    ));

  return (
    <Animated.ScrollView
      contentContainerStyle={styles.scroll}
      keyboardShouldPersistTaps="handled"
      showsVerticalScrollIndicator={false}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} tintColor={colors.labelSecondary} />}
    >
      {onboardedLine ? (
        <Animated.View entering={FadeIn.duration(200)} exiting={FadeOut.duration(200)} style={styles.done} accessibilityLiveRegion="polite">
          <Text style={styles.doneText}>{onboardedLine}</Text>
        </Animated.View>
      ) : null}
      <PlainRow label="Onboard a host" onPress={() => router.push(routes.onboardHost)} />
      <Text style={styles.section} accessibilityRole="header">
        Venue applications
      </Text>
      <View style={styles.list}>{applicationPart}</View>
      <Text style={styles.section} accessibilityRole="header">
        Parties waiting for review
      </Text>
      <View style={styles.list}>{partyPart}</View>
      <Text style={styles.section} accessibilityRole="header">
        Signs to review
      </Text>
      <View style={styles.list}>{signPart}</View>
      <Text style={styles.section} accessibilityRole="header">
        Reports
      </Text>
      <View style={styles.list}>{reportPart}</View>
    </Animated.ScrollView>
  );
}

const styles = StyleSheet.create({
  scroll: {
    paddingHorizontal: layout.screenMargin,
    paddingBottom: spacing.xxxl,
  },
  section: {
    ...typography.footnote,
    fontWeight: '600',
    color: colors.labelSecondary,
    marginTop: spacing.base,
    marginBottom: spacing.sm,
  },
  done: {
    backgroundColor: colors.earned,
    borderRadius: radii.card,
    paddingHorizontal: spacing.base,
    paddingVertical: spacing.md,
    marginBottom: spacing.sm,
  },
  doneText: {
    ...typography.subheadline,
    fontWeight: '600',
    color: colors.ink,
  },
  list: {
    gap: spacing.md,
    minHeight: 80,
  },
});
