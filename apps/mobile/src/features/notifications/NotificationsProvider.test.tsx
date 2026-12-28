import { act, fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import * as Notifications from 'expo-notifications';
import { Text } from 'react-native';

import { AuthProvider, useAuth } from '@/contexts/AuthContext';
import { DRIVER_EMAIL, saveSessionFor } from '@/testing/session';

import { NotificationSettingsCard } from './components/NotificationSettingsCard';
import { NotificationsProvider } from './NotificationsProvider';
import { setPendingTap } from './pendingTap';
import * as api from './services/notificationsApi';

// Push tokens need an EAS project id (app.json → extra.eas.projectId after `eas init`).
jest.mock('expo-constants', () => ({ __esModule: true, default: { expoConfig: { extra: { eas: { projectId: 'test-project' } } } } }));
jest.mock('./services/notificationsApi', () => ({
  registerDevice: jest.fn(async () => 'device-1'),
  removeDevice: jest.fn(async () => undefined),
  getPreferences: jest.fn(async () => ({ tripUpdates: true, chatMessages: true })),
  updatePreferences: jest.fn(async (prefs: unknown) => prefs),
  getUnreadCount: jest.fn(async () => 3),
  markRead: jest.fn(async () => undefined),
}));

function SignOut() {
  const { user, signOut } = useAuth();
  return user ? <Text onPress={signOut}>Sign out</Text> : <Text>Signed out</Text>;
}

async function renderSignedIn() {
  const user = await saveSessionFor(DRIVER_EMAIL);
  await render(
    <AuthProvider>
      <NotificationsProvider>
        <NotificationSettingsCard />
        <SignOut />
      </NotificationsProvider>
    </AuthProvider>,
  );
  await waitFor(() => expect(api.registerDevice).toHaveBeenCalled());
  return user;
}

describe('NotificationsProvider', () => {
  it('registers the push token after sign-in, sets the badge, and removes the registration on sign-out', async () => {
    await renderSignedIn();
    expect(api.registerDevice).toHaveBeenCalledWith('ExponentPushToken[test]', expect.stringMatching(/ios|android/));
    await waitFor(() => expect(Notifications.setBadgeCountAsync).toHaveBeenCalledWith(3));

    await fireEvent.press(screen.getByText('Sign out'));

    await screen.findByText('Signed out');
    expect(api.removeDevice).toHaveBeenCalledWith('device-1');
  });

  it('saves a switch, and puts it back with a message when saving fails', async () => {
    await renderSignedIn();
    jest.mocked(api.updatePreferences).mockRejectedValueOnce(new Error('offline'));

    await fireEvent(screen.getByLabelText('Chat messages'), 'valueChange', false);

    expect(api.updatePreferences).toHaveBeenCalledWith({ tripUpdates: true, chatMessages: false });
    expect(await screen.findByText(/Couldn’t save your notification settings/)).toBeOnTheScreen();
    expect(screen.getByLabelText('Chat messages')).toHaveProp('value', true);
  });

  it('marks a tapped notification read', async () => {
    const user = await renderSignedIn();

    await act(async () =>
      setPendingTap({ id: 'phone-1', type: 'trip-assigned', userId: user.id, data: { notificationId: 'n-1', tripId: 'TRP-2208' } }),
    );

    await waitFor(() => expect(api.markRead).toHaveBeenCalledWith(['n-1']));
  });
});
