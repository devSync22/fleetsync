import * as SecureStore from 'expo-secure-store';
import { router } from 'expo-router';
import { createContext, use, useEffect, useRef, useState, type ReactNode } from 'react';
import { AppState, Platform } from 'react-native';

import { onBeforeSignOut, useAuth } from '@/contexts/AuthContext';
import type { AuthUser } from '@/features/auth/types';
import { chatRoomHref } from '@/features/chat';
import { tripHref } from '@/features/trips';

import { onPendingTap, takePendingTap } from './pendingTap';
import { getPreferences, getUnreadCount, markRead, registerDevice, removeDevice, updatePreferences } from './services/notificationsApi';
import { notificationsService } from './services/notificationsService';
import type { NotificationPermission, NotificationPrefs, NotificationTap } from './types';

const DEFAULT_PREFS: NotificationPrefs = { tripUpdates: true, chatMessages: true };
/** This phone's registration id (from POST /notifications/devices), kept so sign-out can delete it after a restart. */
const DEVICE_KEY = 'fleetsync.notifications.deviceId';

type NotificationsContextValue = {
  /** Null while checking. */
  permission: NotificationPermission | null;
  prefs: NotificationPrefs;
  setPref: (key: keyof NotificationPrefs, value: boolean) => void;
  /** Set when saving a switch failed (the switch is put back). */
  prefsError: string | null;
};

const NotificationsContext = createContext<NotificationsContextValue | null>(null);

export function openTap(tap: NotificationTap, user: AuthUser) {
  // A tap on someone else's notification (another user signed in since) opens nothing.
  if (tap.userId !== user.id) return;
  const { tripId, roomId, participantId } = tap.data;
  if (tap.type === 'chat-message') {
    if (roomId) router.navigate(chatRoomHref(user.role, roomId, participantId));
    return;
  }
  // Trip screens are driver-only.
  if (user.role !== 'driver') return;
  if (tap.type === 'trip-cancelled') router.navigate('/driver/home');
  else if (tripId) router.navigate(tripHref(tripId));
}

/** Registers this phone for push and saves the registration id. Best effort: without push the app still works. */
async function registerThisPhone() {
  if (Platform.OS !== 'ios' && Platform.OS !== 'android') return;
  const token = await notificationsService.getPushToken();
  if (!token) return;
  const id = await registerDevice(token, Platform.OS);
  await SecureStore.setItemAsync(DEVICE_KEY, id);
}

/** Deletes this phone's registration, so the next user of the phone doesn't get this user's pushes. */
async function unregisterThisPhone() {
  const id = await SecureStore.getItemAsync(DEVICE_KEY);
  if (!id) return;
  await removeDevice(id).catch(() => undefined);
  await SecureStore.deleteItemAsync(DEVICE_KEY);
}

/**
 * Push notifications for the signed-in driver or mechanic: asks permission after sign-in, registers the phone's
 * Expo push token with the API (and removes it on sign-out), keeps the app icon badge at the unread count,
 * loads and saves the Profile switches, and opens taps (marking them read).
 * Wraps the driver and mechanic areas.
 */
export function NotificationsProvider({ children }: { children: ReactNode }) {
  const { user } = useAuth();
  const [permission, setPermission] = useState<NotificationPermission | null>(null);
  const [prefs, setPrefs] = useState<NotificationPrefs>(DEFAULT_PREFS);
  const [prefsError, setPrefsError] = useState<string | null>(null);
  // The last switches the server confirmed, to put back when a save fails.
  const savedPrefsRef = useRef(DEFAULT_PREFS);

  const userId = user?.id;

  // After sign-in: switches, permission, push registration and badge; before sign-out: unregister.
  useEffect(() => {
    if (!userId) return undefined;
    let cancelled = false;
    const refreshBadge = () =>
      getUnreadCount()
        .then((count) => notificationsService.setBadgeCount(count))
        .catch(() => undefined);

    getPreferences()
      .then((saved) => {
        if (cancelled) return;
        savedPrefsRef.current = saved;
        setPrefs(saved);
      })
      .catch(() => undefined);
    notificationsService.requestPermission().then((status) => {
      if (cancelled) return;
      setPermission(status);
      if (status === 'granted') registerThisPhone().catch(() => undefined);
    });
    refreshBadge();
    // Coming back to the app: the badge and the settings banner follow what changed meanwhile.
    const subscription = AppState.addEventListener('change', (state) => {
      if (state !== 'active') return;
      notificationsService.getPermissionStatus().then((status) => !cancelled && setPermission(status));
      refreshBadge();
    });
    const removeSignOutTask = onBeforeSignOut(unregisterThisPhone);
    return () => {
      cancelled = true;
      subscription.remove();
      removeSignOutTask();
      notificationsService.clearAll().catch(() => undefined);
    };
  }, [userId]);

  // Opens a tapped notification — also one tapped while signed out, once this user signs in.
  useEffect(() => {
    if (!user) return undefined;
    const open = () => {
      const tap = takePendingTap();
      if (!tap) return;
      openTap(tap, user);
      const { notificationId } = tap.data;
      if (tap.userId === user.id && notificationId) {
        markRead([notificationId])
          .then(getUnreadCount)
          .then((count) => notificationsService.setBadgeCount(count))
          .catch(() => undefined);
      }
    };
    open();
    return onPendingTap(open);
  }, [user]);

  function setPref(key: keyof NotificationPrefs, value: boolean) {
    const next = { ...prefs, [key]: value };
    setPrefs(next);
    setPrefsError(null);
    updatePreferences(next)
      .then((saved) => {
        savedPrefsRef.current = saved;
      })
      .catch(() => {
        setPrefs(savedPrefsRef.current);
        setPrefsError('Couldn’t save your notification settings. Check your connection and try again.');
      });
  }

  return <NotificationsContext value={{ permission, prefs, setPref, prefsError }}>{children}</NotificationsContext>;
}

export function useNotifications(): NotificationsContextValue {
  const context = use(NotificationsContext);
  if (!context) throw new Error('useNotifications must be used inside <NotificationsProvider>.');
  return context;
}
