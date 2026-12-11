import { Alert } from 'react-native';
import { useNavigation, usePreventRemove } from '@react-navigation/native';
import * as Haptics from 'expo-haptics';

/**
 * Asks "Discard changes?" before a host form with unsaved changes is closed: Cancel, the swipe down on a
 * modal, or the back gesture. Pass `dirty && !saving`, so a successful save closes the form without asking.
 */
export function useConfirmDiscard(unsaved: boolean) {
  const navigation = useNavigation();
  usePreventRemove(unsaved, ({ data }) => {
    Haptics.notificationAsync(Haptics.NotificationFeedbackType.Warning);
    Alert.alert('Discard changes?', 'What you changed here will be lost.', [
      { text: 'Keep editing', style: 'cancel' },
      { text: 'Discard', style: 'destructive', onPress: () => navigation.dispatch(data.action) },
    ]);
  });
}
