import * as Notifications from 'expo-notifications';

// Test only: sets which thread is on screen, as ChatRoomScreen does.
import { setVisibleThread } from '@/features/chat/visibleThread';

import { expoNotificationsService } from './expoNotificationsService';

const getPermissions = jest.mocked(Notifications.getPermissionsAsync);
const requestPermissions = jest.mocked(Notifications.requestPermissionsAsync);

type Permission = Awaited<ReturnType<typeof Notifications.getPermissionsAsync>>;
const permission = (status: 'granted' | 'denied' | 'undetermined', canAskAgain = true) =>
  ({ granted: status === 'granted', status, canAskAgain, expires: 'never' }) as Permission;

describe('notification permission rules', () => {
  it('returns "granted" without asking again when already allowed', async () => {
    getPermissions.mockResolvedValueOnce(permission('granted'));
    await expect(expoNotificationsService.requestPermission()).resolves.toBe('granted');
    expect(requestPermissions).not.toHaveBeenCalled();
  });

  it('does not prompt when the user denied and the phone won’t ask again', async () => {
    getPermissions.mockResolvedValueOnce(permission('denied', false));
    await expect(expoNotificationsService.requestPermission()).resolves.toBe('denied');
    expect(requestPermissions).not.toHaveBeenCalled();
  });

  it('prompts when not decided yet and returns the answer', async () => {
    getPermissions.mockResolvedValueOnce(permission('undetermined'));
    requestPermissions.mockResolvedValueOnce(permission('granted'));
    await expect(expoNotificationsService.requestPermission()).resolves.toBe('granted');
    expect(requestPermissions).toHaveBeenCalledTimes(1);
  });

  it('keeps "undetermined" when the prompt is dismissed', async () => {
    getPermissions.mockResolvedValueOnce(permission('undetermined'));
    requestPermissions.mockResolvedValueOnce(permission('undetermined'));
    await expect(expoNotificationsService.requestPermission()).resolves.toBe('undetermined');
  });

  it('treats an error from the phone as "denied"', async () => {
    getPermissions.mockRejectedValueOnce(new Error('native module missing'));
    await expect(expoNotificationsService.requestPermission()).resolves.toBe('denied');
    getPermissions.mockRejectedValueOnce(new Error('native module missing'));
    await expect(expoNotificationsService.getPermissionStatus()).resolves.toBe('denied');
  });
});

describe('notification taps', () => {
  type Response = Parameters<Parameters<typeof Notifications.addNotificationResponseReceivedListener>[0]>[0];
  const response = (data: Record<string, unknown> | null, actionIdentifier = Notifications.DEFAULT_ACTION_IDENTIFIER) =>
    ({ actionIdentifier, notification: { request: { identifier: 'ntf-1', content: { data } } } }) as unknown as Response;

  function tapWith(data: Record<string, unknown> | null, actionIdentifier?: string) {
    const listener = jest.fn();
    jest.mocked(Notifications.getLastNotificationResponse).mockReturnValueOnce(response(data, actionIdentifier));
    expoNotificationsService.onNotificationTapped(listener)();
    return listener;
  }

  it('reads the API’s push data into the app’s tap (trip number and order number as ids)', () => {
    const listener = tapWith({
      notificationId: 'n-1',
      type: 'trip-assigned',
      userId: 'usr-drv-014',
      tripId: '0193f000-0000-7000-8000-000000002208',
      tripNumber: 'TRP-2208',
      orderNumber: 'ORD-1053',
      extra: 'x',
      threadId: 7,
    });
    expect(listener).toHaveBeenCalledWith({
      id: 'ntf-1',
      type: 'trip-assigned',
      userId: 'usr-drv-014',
      data: { notificationId: 'n-1', tripId: 'TRP-2208', orderId: 'ORD-1053', roomId: 'ORD-1053' },
    });
  });

  it('ignores the old snake_case type names', () => {
    expect(tapWith({ type: 'trip_assigned', userId: 'usr-drv-014' })).not.toHaveBeenCalled();
  });

  it('ignores a tap with an unknown type or no user', () => {
    expect(tapWith({ type: 'promo', userId: 'usr-drv-014' })).not.toHaveBeenCalled();
    expect(tapWith({ type: 'trip-assigned' })).not.toHaveBeenCalled();
    expect(tapWith(null)).not.toHaveBeenCalled();
  });

  it('ignores actions other than opening the notification', () => {
    expect(tapWith({ type: 'trip-assigned', userId: 'usr-drv-014' }, 'dismiss')).not.toHaveBeenCalled();
  });
});

describe('notifications while the app is open', () => {
  // Registered once when the service module loads.
  const handler = jest.mocked(Notifications.setNotificationHandler).mock.calls[0][0]!;
  const chatPush = (orderNumber: string, participantId: string) =>
    ({ request: { content: { data: { type: 'chat-message', userId: 'me', orderNumber, participantId } } } }) as unknown as Notifications.Notification;

  afterEach(() => setVisibleThread(null));

  it('hides a chat push for the thread on screen and shows one for any other thread', async () => {
    setVisibleThread({ roomId: 'ORD-1053', participantId: 'coord-1' });

    expect(await handler.handleNotification(chatPush('ORD-1053', 'coord-1'))).toMatchObject({ shouldShowBanner: false, shouldShowList: false });
    expect(await handler.handleNotification(chatPush('ORD-1053', 'mec-1'))).toMatchObject({ shouldShowBanner: true });
    expect(await handler.handleNotification(chatPush('ORD-2000', 'coord-1'))).toMatchObject({ shouldShowBanner: true });
  });
});
