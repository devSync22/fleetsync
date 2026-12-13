/** The types this app opens (the API's kebab-case names). Others are shown by the phone but open nothing. */
export type NotificationType = 'trip-assigned' | 'chat-message' | 'trip-cancelled' | 'trip-updated';

export type NotificationData = {
  /** The server's notification id, so opening it marks it read. */
  notificationId?: string;
  /** The trip number (TRP-2208): the app's trip screens are keyed by it. */
  tripId?: string;
  /** The order number (ORD-1053). */
  orderId?: string;
  /** Chat only: the order's room (its order number). */
  roomId?: string;
  threadId?: string;
  /** Chat only: the sender, so a tap opens their thread (`?with=`). */
  participantId?: string;
};

/** What a notification tap carries back into the app. */
export type NotificationTap = {
  /** The phone's id for the shown notification. */
  id: string;
  type: NotificationType;
  /** Who it is for: a tap after sign-out only opens it for the same user. */
  userId: string;
  data: NotificationData;
};

export type NotificationPermission = 'granted' | 'denied' | 'undetermined';

/** On/off switches on Profile (GET/PUT /api/notifications/preferences). Off = neither stored nor pushed. */
export type NotificationPrefs = {
  tripUpdates: boolean;
  chatMessages: boolean;
};

/** What the phone does (expo-notifications). The FleetSync API calls are in `services/notificationsApi.ts`. */
export interface NotificationsService {
  requestPermission(): Promise<NotificationPermission>;
  getPermissionStatus(): Promise<NotificationPermission>;
  /** This phone's Expo push token, or null where push can't work (Expo Go, simulator, no EAS project id). */
  getPushToken(): Promise<string | null>;
  /** The number on the app icon. */
  setBadgeCount(count: number): Promise<void>;
  /** Taps on a notification, including the one that cold-started the app. Returns an unsubscribe function. */
  onNotificationTapped(listener: (tap: NotificationTap) => void): () => void;
  /** Removes shown notifications and the badge (sign-out). */
  clearAll(): Promise<void>;
}
