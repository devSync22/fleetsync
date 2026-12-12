import Constants from 'expo-constants';
import * as Notifications from 'expo-notifications';
import { AndroidImportance } from 'expo-notifications';
import { Platform } from 'react-native';

import { isThreadVisible } from '@/features/chat';

import type { NotificationData, NotificationPermission, NotificationsService, NotificationTap, NotificationType } from '../types';

/**
 * Remote push from the FleetSync API through Expo's push service. Push needs a development build
 * (`npx expo run:android`), not Expo Go, and an EAS project id in app.json (`eas init`).
 */

const CHANNEL_ID = 'default';
const TYPES: readonly NotificationType[] = ['trip-assigned', 'chat-message', 'trip-cancelled', 'trip-updated'];

const text = (value: unknown) => (typeof value === 'string' && value ? value : undefined);

/** The push `data` the API sends: { notificationId, type, userId, tripNumber, orderNumber, threadId, participantId, … }. */
function toData(raw: Record<string, unknown>): NotificationData {
  const data: NotificationData = {
    notificationId: text(raw.notificationId),
    tripId: text(raw.tripNumber),
    orderId: text(raw.orderNumber),
    roomId: text(raw.orderNumber),
    threadId: text(raw.threadId),
    participantId: text(raw.participantId),
  };
  return Object.fromEntries(Object.entries(data).filter(([, value]) => value !== undefined));
}

/** A chat push for the thread already on screen is not shown (the server pushes even while the app is open). */
function isForVisibleThread(notification: Notifications.Notification) {
  const raw = (notification.request.content.data ?? {}) as Record<string, unknown>;
  const { roomId, participantId } = toData(raw);
  return raw.type === 'chat-message' && !!roomId && !!participantId && isThreadVisible(roomId, participantId);
}

// Show notifications while the app is open too (e.g. a chat reply while on the Home tab).
Notifications.setNotificationHandler({
  handleNotification: async (notification) => {
    const show = !isForVisibleThread(notification);
    return {
      shouldShowBanner: show,
      shouldShowList: show,
      // Android hides the drop-down banner when sound is off.
      shouldPlaySound: show,
      shouldSetBadge: false,
    };
  },
});

function toPermission(response: Notifications.NotificationPermissionsStatus): NotificationPermission {
  if (response.granted) return 'granted';
  return response.status === 'undetermined' ? 'undetermined' : 'denied';
}

// Android 13+ only shows the permission prompt once a channel exists.
async function ensureChannel() {
  if (Platform.OS !== 'android') return;
  await Notifications.setNotificationChannelAsync(CHANNEL_ID, {
    name: 'Trips and chat',
    importance: AndroidImportance.HIGH,
  });
}

/** Reads a tap's payload. It comes from outside the app, so every field is checked. */
function parseTap(response: Notifications.NotificationResponse): NotificationTap | null {
  const raw = response.notification.request.content.data as Record<string, unknown> | null;
  if (!raw || typeof raw.userId !== 'string' || !TYPES.includes(raw.type as NotificationType)) return null;
  return { id: response.notification.request.identifier, type: raw.type as NotificationType, userId: raw.userId, data: toData(raw) };
}

export const expoNotificationsService: NotificationsService = {
  async getPermissionStatus() {
    try {
      return toPermission(await Notifications.getPermissionsAsync());
    } catch {
      return 'denied';
    }
  },

  async requestPermission() {
    try {
      await ensureChannel();
      const current = await Notifications.getPermissionsAsync();
      if (current.granted || !current.canAskAgain) return toPermission(current);
      return toPermission(await Notifications.requestPermissionsAsync());
    } catch {
      return 'denied';
    }
  },

  async getPushToken() {
    const projectId = Constants.expoConfig?.extra?.eas?.projectId ?? Constants.easConfig?.projectId;
    if (!projectId) return null;
    try {
      return (await Notifications.getExpoPushTokenAsync({ projectId })).data;
    } catch {
      // Expo Go, a simulator or no network: no push on this phone.
      return null;
    }
  },

  async setBadgeCount(count) {
    await Notifications.setBadgeCountAsync(count);
  },

  onNotificationTapped(listener) {
    const handled = new Set<string>();
    const handle = (response: Notifications.NotificationResponse) => {
      if (response.actionIdentifier !== Notifications.DEFAULT_ACTION_IDENTIFIER) return;
      const tap = parseTap(response);
      if (!tap || handled.has(tap.id)) return;
      handled.add(tap.id);
      // So a reload doesn't open the same tap again.
      Notifications.clearLastNotificationResponse();
      listener(tap);
    };
    // The tap that opened the app from closed.
    const last = Notifications.getLastNotificationResponse();
    if (last) handle(last);
    const subscription = Notifications.addNotificationResponseReceivedListener(handle);
    return () => subscription.remove();
  },

  async clearAll() {
    await Promise.all([Notifications.dismissAllNotificationsAsync(), Notifications.setBadgeCountAsync(0)]);
  },
};
