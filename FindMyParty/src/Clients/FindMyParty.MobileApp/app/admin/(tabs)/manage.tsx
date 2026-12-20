import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Alert, RefreshControl, StyleSheet, View } from 'react-native';
import ReanimatedSwipeable from 'react-native-gesture-handler/ReanimatedSwipeable';
import Animated, { LinearTransition } from 'react-native-reanimated';
import * as Haptics from 'expo-haptics';
import { router, useLocalSearchParams } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { AdminScreen } from '@/components/admin/admin-screen';
import { DashboardSectionHeader } from '@/components/admin/dashboard-section-header';
import { HostPartyCard } from '@/components/admin/host-party-card';
import { chooseOption } from '@/components/admin/option-sheet';
import { PressableScale } from '@/components/afterglow/motion';
import { Empty, Failed, Loading } from '@/components/afterglow/state';
import { Display } from '@/components/afterglow/text';
import { dayWord, euros, timeRange } from '@/components/host/format';
import { SENT_FOR_REVIEW, isInReview } from '@/components/host/host-application';
import { Icon } from '@/components/ui/icon';
import { SwipeDeleteAction, SWIPE_DEFAULTS } from '@/components/ui/swipe-delete-action';
import { keys } from '@/hooks/queries';
import { useHostDashboard, toCardStatus } from '@/hooks/useHostDashboard';
import { errorText } from '@/services/errorText';
import { partyService } from '@/services/partyService';
import { resolveMediaUrl } from '@/constants/api';
import type { HostParty } from '@/types/api';
import { colors, layout, radii, spacing } from '@/theme';

type GroupKey = 'draft' | 'review' | 'ahead' | 'past' | 'cancelled';

/** Past nights and cancelled parties shown before "Show all": the list grows every week. */
const OLDER_SHOWN = 5;

type StatusGroup = {
  key: GroupKey;
  title: string;
  items: HostParty[];
};

/** Where a party sits in the list. A published party that has ended is a past night. */
function groupOf(party: HostParty, now: number): GroupKey {
  const status = toCardStatus(party.status);
  if (status === 'draft' || status === 'cancelled' || status === 'review') return status;
  return new Date(party.endsAt).getTime() <= now ? 'past' : 'ahead';
}

/** Drafts, then parties in review, then what is coming up (soonest first), then past nights (latest first), then cancelled. */
function groupParties(parties: HostParty[], now: number): StatusGroup[] {
  const groups: StatusGroup[] = [
    { key: 'draft', title: 'Drafts', items: [] },
    { key: 'review', title: 'In review', items: [] },
    { key: 'ahead', title: 'Coming up', items: [] },
    { key: 'past', title: 'Past nights', items: [] },
    { key: 'cancelled', title: 'Cancelled', items: [] },
  ];
  for (const party of parties) groups.find((g) => g.key === groupOf(party, now))?.items.push(party);
  const time = (p: HostParty) => new Date(p.startsAt).getTime();
  for (const group of groups) {
    group.items.sort((a, b) => (group.key === 'past' || group.key === 'cancelled' ? time(b) - time(a) : time(a) - time(b)));
  }
  return groups.filter((g) => g.items.length > 0);
}

export default function ManagePartiesScreen() {
  const { loading, error, refreshing, refresh, parties, removeParty } = useHostDashboard();
  const client = useQueryClient();
  // Parties with a publish, cancel or delete on its way: their actions wait. The ref answers at once, the
  // state redraws the row.
  const busyRef = useRef(new Set<string>());
  const [busyIds, setBusyIds] = useState<ReadonlySet<string>>(new Set());
  const [showAll, setShowAll] = useState<Partial<Record<GroupKey, boolean>>>({});

  /** Runs `work` for the party unless something already runs for it. */
  const withBusy = useCallback(async (partyId: string, work: () => Promise<void>) => {
    if (busyRef.current.has(partyId)) return;
    busyRef.current.add(partyId);
    setBusyIds(new Set(busyRef.current));
    try {
      await work();
    } finally {
      busyRef.current.delete(partyId);
      setBusyIds(new Set(busyRef.current));
    }
  }, []);

  /** A party changed state: the guest lists, its page and the Live tab read it again too. */
  const partyChanged = useCallback(
    (partyId: string) => {
      client.invalidateQueries({ queryKey: keys.parties });
      client.invalidateQueries({ queryKey: keys.party(partyId) });
      client.invalidateQueries({ queryKey: keys.venues });
      client.invalidateQueries({ queryKey: keys.hostLive });
    },
    [client],
  );
  const { newPartyId, updatedPartyId } = useLocalSearchParams<{
    newPartyId?: string;
    updatedPartyId?: string;
  }>();

  // The card to highlight this paint, captured once so a later refresh re-render
  // can't re-trigger it. Cleared from the route after first paint below.
  const highlightId = newPartyId ?? updatedPartyId ?? null;
  const [pulseId] = useState<string | null>(highlightId);
  useEffect(() => {
    if (highlightId) {
      // Drop the param so a tab revisit doesn't replay the highlight.
      router.setParams({ newPartyId: undefined, updatedPartyId: undefined });
    }
    // Run once for the incoming param; subsequent renders keep `pulseId` until
    // the host navigates away.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const goCreate = () => router.push('/admin/create');

  const openBookings = useCallback((party: HostParty) => {
    router.push({
      pathname: '/admin/party-bookings',
      params: { partyId: party.id, partyTitle: party.title },
    });
  }, []);

  // ─── Per-status actions ───
  const handleEdit = useCallback((party: HostParty) => {
    router.push({ pathname: '/admin/edit', params: { partyId: party.id } });
  }, []);

  const handlePublish = useCallback(
    (party: HostParty) =>
      withBusy(party.id, async () => {
        try {
          const said = await partyService.publishParty(party.id);
          Haptics.notificationAsync(Haptics.NotificationFeedbackType.Success);
          partyChanged(party.id);
          await refresh();
          // A new host's party waits for an admin: say so, or the host wonders why guests cannot see it.
          const status = said ?? client.getQueryData<HostParty[]>(keys.hostParties)?.find((p) => p.id === party.id)?.status;
          if (isInReview(status)) Alert.alert(SENT_FOR_REVIEW.title, SENT_FOR_REVIEW.body);
        } catch (error) {
          Haptics.notificationAsync(Haptics.NotificationFeedbackType.Error);
          Alert.alert('Not published', errorText(error));
        }
      }),
    [refresh, withBusy, partyChanged, client],
  );

  const handleDeleteDraft = useCallback(
    (party: HostParty) => {
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Warning);
      Alert.alert('Delete draft', 'This deletes the draft for good. Continue?', [
        { text: 'Cancel', style: 'cancel' },
        {
          text: 'Delete',
          style: 'destructive',
          onPress: () =>
            withBusy(party.id, async () => {
              try {
                await partyService.deleteParty(party.id);
                removeParty(party.id);
              } catch (error) {
                Alert.alert('Not deleted', errorText(error));
              }
            }),
        },
      ]);
    },
    [removeParty, withBusy],
  );

  const handleCancelParty = useCallback(
    (party: HostParty) => {
      Haptics.notificationAsync(Haptics.NotificationFeedbackType.Warning);
      Alert.alert('Cancel party', 'This cancels the party for everyone holding a pass. Continue?', [
        { text: 'Go back', style: 'cancel' },
        {
          text: 'Cancel party',
          style: 'destructive',
          onPress: () =>
            withBusy(party.id, async () => {
              try {
                await partyService.cancelParty(party.id);
                partyChanged(party.id);
                await refresh();
              } catch (error) {
                Alert.alert('Not cancelled', errorText(error));
              }
            }),
        },
      ]);
    },
    [refresh, withBusy, partyChanged],
  );

  // The "more" menu: a draft can be edited, published or deleted; a party in review edited or deleted; a
  // party still to come can have its line-up changed or be cancelled.
  const openActions = useCallback(
    (party: HostParty) => {
      if (busyRef.current.has(party.id)) return;
      if (toCardStatus(party.status) === 'review') {
        // Waiting for an admin: it can still change (and stays in review) or go.
        chooseOption(party.title, ['Edit', 'Delete'], (index) => {
          if (index === 0) handleEdit(party);
          else handleDeleteDraft(party);
        });
        return;
      }
      if (toCardStatus(party.status) === 'draft') {
        chooseOption(party.title, ['Edit', 'Publish', 'Delete draft'], (index) => {
          if (index === 0) handleEdit(party);
          else if (index === 1) handlePublish(party);
          else handleDeleteDraft(party);
        });
        return;
      }
      chooseOption(party.title, ['Edit line-up', 'Cancel party'], (index) => {
        if (index === 0) handleEdit(party);
        else handleCancelParty(party);
      });
    },
    [handleEdit, handlePublish, handleDeleteDraft, handleCancelParty],
  );

  // Read once per list change; a party ending while the tab is open moves on the next refresh.
  const groups = useMemo(() => groupParties(parties, Date.now()), [parties]);

  let body: React.ReactNode;
  if (loading) {
    body = <Loading />;
  } else if (error) {
    body = <Failed error={error} onRetry={refresh} />;
  } else if (parties.length === 0) {
    body = <Empty title="No parties yet" body="Create your first party with the plus above." />;
  } else {
    body = groups.map((group) => {
      const older = group.key === 'past' || group.key === 'cancelled';
      const capped = older && !showAll[group.key] && group.items.length > OLDER_SHOWN;
      const items = capped ? group.items.slice(0, OLDER_SHOWN) : group.items;
      return (
        // Rows glide into place when a party is removed or changes section.
        <Animated.View key={group.key} layout={LinearTransition.springify()} style={styles.group}>
          <DashboardSectionHeader
            title={group.title}
            action={
              capped
                ? { label: `Show all ${group.items.length}`, onPress: () => setShowAll((prev) => ({ ...prev, [group.key]: true })) }
                : undefined
            }
          />
          {items.map((party) => (
            <Animated.View key={party.id} layout={LinearTransition.springify()}>
              <PartyRow
                party={party}
                past={group.key === 'past'}
                highlighted={party.id === pulseId}
                busy={busyIds.has(party.id)}
                onOpen={openBookings}
                onMore={openActions}
                onDelete={handleDeleteDraft}
                onCancel={handleCancelParty}
              />
            </Animated.View>
          ))}
        </Animated.View>
      );
    });
  }

  return (
    <AdminScreen
      showBack={false}
      keyboardAvoiding={false}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} tintColor={colors.labelSecondary} />}
    >
      <View style={styles.header}>
        <Display size="lg" accessibilityRole="header">
          Parties
        </Display>
        <PressableScale
          onPress={goCreate}
          hitSlop={layout.hitSlop}
          style={styles.create}
          accessibilityRole="button"
          accessibilityLabel="Create a party"
        >
          <Icon sfSymbol="plus" ionicon="add" size={20} color={colors.label} />
        </PressableScale>
      </View>
      {body}
    </AdminScreen>
  );
}

type PartyRowProps = {
  party: HostParty;
  /** Ended: it only opens its bookings. */
  past: boolean;
  highlighted: boolean;
  /** A publish, cancel or delete is on its way: shown dimmed, its actions wait. */
  busy: boolean;
  onOpen: (party: HostParty) => void;
  onMore: (party: HostParty) => void;
  onDelete: (party: HostParty) => void;
  onCancel: (party: HostParty) => void;
};

/**
 * One party: its card, with a swipe to delete (a draft, or one in review) or cancel (a party still to come).
 * A cancelled party or a past night only opens.
 */
function PartyRow({ party, past, highlighted, busy, onOpen, onMore, onDelete, onCancel }: PartyRowProps) {
  const status = toCardStatus(party.status);
  const card = (
    <View style={busy && styles.busy} accessibilityState={{ busy }} pointerEvents={busy ? 'none' : 'auto'}>
      <HostPartyCard
        imageUrl={resolveMediaUrl(party.imageUrl)}
        title={party.title}
        status={status}
        when={`${dayWord(party.startsAt)}, ${timeRange(party.startsAt, party.endsAt)}`}
        lineup={party.lineupText}
        passesOut={party.ticketsSold}
        capacity={party.capacity}
        worth={party.revenue > 0 ? euros(Math.round(party.revenue)) : undefined}
        isNew={highlighted}
        onPress={() => onOpen(party)}
        onMorePress={status === 'cancelled' || past ? undefined : () => onMore(party)}
      />
    </View>
  );

  if (status === 'cancelled' || past) return card;

  // A party in review is not live yet: like a draft, it is deleted rather than cancelled.
  const isDraft = status === 'draft' || status === 'review';
  return (
    <ReanimatedSwipeable
      friction={SWIPE_DEFAULTS.friction}
      rightThreshold={SWIPE_DEFAULTS.rightThreshold}
      overshootRight={false}
      overshootFriction={SWIPE_DEFAULTS.overshootFriction}
      activeOffsetX={SWIPE_DEFAULTS.activeOffsetX}
      containerStyle={styles.swipeContainer}
      renderRightActions={(progress) => (
        <SwipeDeleteAction
          progress={progress}
          label={isDraft ? 'Delete' : 'Cancel'}
          onPress={() => (isDraft ? onDelete(party) : onCancel(party))}
        />
      )}
    >
      {card}
    </ReanimatedSwipeable>
  );
}

const styles = StyleSheet.create({
  header: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: spacing.md,
    marginBottom: spacing.lg,
  },
  create: {
    width: layout.minTouchTarget,
    height: layout.minTouchTarget,
    borderRadius: radii.card,
    backgroundColor: colors.action,
    alignItems: 'center',
    justifyContent: 'center',
  },
  group: {
    marginBottom: spacing.xl,
    gap: spacing.md,
  },
  busy: {
    opacity: 0.5,
  },
  swipeContainer: {
    borderRadius: radii.card,
    overflow: 'hidden',
  },
});
