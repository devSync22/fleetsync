import { apiClient } from '@/services/apiClient';

import type { NotificationPrefs } from '../types';

/** The FleetSync API's /api/notifications routes the phone uses. Devices and preferences are driver/mechanic only. */

/** POST /notifications/devices: 201 new, or 200 when the token was already registered (it moves to this user). */
export async function registerDevice(pushToken: string, platform: 'ios' | 'android'): Promise<string> {
  const { data } = await apiClient.post<{ id: string }>('/notifications/devices', { pushToken, platform });
  return data.id;
}

/** DELETE /notifications/devices/{id}: this phone gets no more pushes for the user. */
export async function removeDevice(id: string): Promise<void> {
  await apiClient.delete(`/notifications/devices/${encodeURIComponent(id)}`);
}

export async function getPreferences(): Promise<NotificationPrefs> {
  const { data } = await apiClient.get<NotificationPrefs>('/notifications/preferences');
  return data;
}

export async function updatePreferences(prefs: NotificationPrefs): Promise<NotificationPrefs> {
  const { data } = await apiClient.put<NotificationPrefs>('/notifications/preferences', prefs);
  return data;
}

/** The unread count for the app icon badge (only the count is read; there is no inbox screen on mobile). */
export async function getUnreadCount(): Promise<number> {
  const { data } = await apiClient.get<{ unreadCount: number }>('/notifications', { params: { unreadOnly: true, pageSize: 1 } });
  return data.unreadCount;
}

/** POST /notifications/read: ids that aren't the user's are ignored by the server. */
export async function markRead(ids: string[]): Promise<void> {
  await apiClient.post('/notifications/read', { ids });
}
