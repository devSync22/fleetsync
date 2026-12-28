/**
 * Native modules mocked for every test (runs after Jest is set up, so `beforeEach` is available).
 * Call history is cleared between tests by `clearMocks` in package.json.
 */

// Tests never call the real API: the auth service is swapped for its in-memory test double
// (mock accounts such as Kasun and Ishara, password MOCK_PASSWORD).
jest.mock('@/features/auth/services/authApi', () => jest.requireActual('@/features/auth/mocks/authApiMock'));
// Same for chat: the in-memory rooms and threads (Kasun, Ishara, Nimal) instead of the API and SignalR hub.
jest.mock('@/features/chat/services/chatService', () => ({
  chatService: jest.requireActual('@/features/chat/services/mockChatService').mockChatService,
}));

// Driver trips (reads and steps) and profile: the in-memory mocks (Kasun's TRP-2208…) instead of the API.
jest.mock('@/features/trips/services/tripsApi', () => ({
  ...jest.requireActual('@/features/trips/services/tripsApi'),
  ...jest.requireActual('@/features/trips/mocks/tripsApiMock'),
}));
jest.mock('@/features/profile/services/profileService', () =>
  jest.requireActual('@/features/profile/mocks/profileServiceMock'),
);

// In-memory secure storage, emptied before each test.
const mockSecureStore = new Map<string, string>();
beforeEach(() => mockSecureStore.clear());

jest.mock('expo-secure-store', () => ({
  getItemAsync: jest.fn(async (key: string) => mockSecureStore.get(key) ?? null),
  setItemAsync: jest.fn(async (key: string, value: string) => {
    mockSecureStore.set(key, value);
  }),
  deleteItemAsync: jest.fn(async (key: string) => {
    mockSecureStore.delete(key);
  }),
}));

// Safe-area insets without a native provider (the library's own Jest mock).
jest.mock('react-native-safe-area-context', () => jest.requireActual('react-native-safe-area-context/jest/mock').default);

// The user cancels the camera / library unless a test says otherwise.
jest.mock('expo-image-picker', () => ({
  requestCameraPermissionsAsync: jest.fn(async () => ({ granted: true, status: 'granted', canAskAgain: true })),
  requestMediaLibraryPermissionsAsync: jest.fn(async () => ({ granted: true, status: 'granted', canAskAgain: true })),
  launchCameraAsync: jest.fn(async () => ({ canceled: true, assets: null })),
  launchImageLibraryAsync: jest.fn(async () => ({ canceled: true, assets: null })),
}));

// Photo compression without the native module: the saved JPEG gets a "-compressed.jpg" URI.
jest.mock('expo-image-manipulator', () => ({
  SaveFormat: { JPEG: 'jpeg', PNG: 'png', WEBP: 'webp' },
  ImageManipulator: {
    manipulate: jest.fn((uri: string) => {
      const context: { resize: jest.Mock; renderAsync: jest.Mock } = {
        resize: jest.fn(() => context),
        renderAsync: jest.fn(async () => ({
          saveAsync: jest.fn(async () => ({ uri: uri.replace(/\.\w+$/, '-compressed.jpg'), width: 0, height: 0 })),
        })),
      };
      return context;
    }),
  },
}));

// Permission granted by default; tests change `getPermissionsAsync` / `requestPermissionsAsync` per case.
jest.mock('expo-notifications', () => ({
  AndroidImportance: { HIGH: 4 },
  DEFAULT_ACTION_IDENTIFIER: 'expo.modules.notifications.actions.DEFAULT',
  setNotificationHandler: jest.fn(),
  setNotificationChannelAsync: jest.fn(async () => null),
  getPermissionsAsync: jest.fn(async () => ({ granted: true, status: 'granted', canAskAgain: true })),
  requestPermissionsAsync: jest.fn(async () => ({ granted: true, status: 'granted', canAskAgain: true })),
  getExpoPushTokenAsync: jest.fn(async () => ({ type: 'expo', data: 'ExponentPushToken[test]' })),
  setBadgeCountAsync: jest.fn(async () => true),
  getLastNotificationResponse: jest.fn(() => null),
  clearLastNotificationResponse: jest.fn(),
  addNotificationResponseReceivedListener: jest.fn(() => ({ remove: jest.fn() })),
  dismissAllNotificationsAsync: jest.fn(async () => undefined),
}));

/**
 * Screens rendered on their own (no navigator): `router` calls are recorded, route params come from
 * `useLocalSearchParams.mockReturnValue(...)`, `useNavigation` is a stub, and focus effects run once on mount.
 * Tests that need real navigation call `jest.unmock('expo-router')` and use `expo-router/testing-library`.
 */
jest.mock('expo-router', () => {
  const { useEffect } = jest.requireActual<typeof import('react')>('react');
  return {
    ...jest.requireActual('expo-router'),
    router: {
      navigate: jest.fn(),
      push: jest.fn(),
      replace: jest.fn(),
      back: jest.fn(),
      dismissTo: jest.fn(),
      canGoBack: jest.fn(() => true),
    },
    useLocalSearchParams: jest.fn(() => ({})),
    // A screen opened on its own: not inside a stack, so no back button.
    useNavigation: () => ({ getState: () => undefined, goBack: jest.fn(), setOptions: jest.fn() }),
    useFocusEffect: (effect: () => void | (() => void)) => useEffect(() => effect(), [effect]),
  };
});
