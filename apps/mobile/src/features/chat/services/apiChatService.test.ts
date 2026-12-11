import { apiClient } from '@/services/apiClient';

import { apiChatService } from './apiChatService';

jest.mock('@/services/apiClient', () => ({
  ...jest.requireActual('@/services/apiClient'),
  apiClient: { get: jest.fn(), post: jest.fn(), defaults: { baseURL: 'http://api.test/api' } },
  getFreshAccessToken: jest.fn(async () => 'token-1'),
}));

// A fake mockHub: records the URL and token factory, and lets a test fire server events.
const mockHub = {
  url: '',
  tokenFactory: undefined as undefined | (() => Promise<string>),
  handlers: new Map<string, (event: unknown) => void>(),
  start: jest.fn(async () => undefined),
  stop: jest.fn(async () => undefined),
};
jest.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: class {
    withUrl(url: string, options: { accessTokenFactory: () => Promise<string> }) {
      mockHub.url = url;
      mockHub.tokenFactory = options.accessTokenFactory;
      return this;
    }
    withAutomaticReconnect() {
      return this;
    }
    build() {
      return {
        on: (name: string, handler: (event: unknown) => void) => mockHub.handlers.set(name, handler),
        onreconnected: jest.fn(),
        start: mockHub.start,
        stop: mockHub.stop,
      };
    }
  },
}));

const get = jest.mocked(apiClient.get);
const post = jest.mocked(apiClient.post);
const COORDINATOR = '0193f000-0000-7000-8000-00000000c001';
const sent = {
  id: 'srv-1',
  clientMessageId: 'cid-1',
  orderNumber: 'ORD-1053',
  threadId: 'srv-thread',
  senderId: 'me',
  kind: 'text',
  text: 'Leaving now',
  sentAt: '2026-12-11T08:00:00Z',
  status: 'sent',
};

beforeEach(async () => {
  mockHub.handlers.clear();
  await apiChatService.connect({ id: 'me', role: 'driver' });
});
afterEach(() => apiChatService.disconnect());

describe('apiChatService', () => {
  it('connects to the hub with a fresh token and stops on disconnect', async () => {
    expect(mockHub.url).toBe('http://api.test/api/chat/hub');
    await expect(mockHub.tokenFactory?.()).resolves.toBe('token-1');
    apiChatService.disconnect();
    expect(mockHub.stop).toHaveBeenCalled();
  });

  it('maps rooms and keeps only people the driver may message', async () => {
    get.mockResolvedValueOnce({
      data: {
        items: [
          {
            orderNumber: 'ORD-1053',
            tripNumber: 'TRP-2208',
            customerName: 'Colombo Pharma',
            route: 'Colombo 10 → Negombo',
            orderStatus: 'in-progress',
            tripStatus: 'in-progress',
            isReadOnly: false,
            unreadCount: 2,
            threadUnread: { [COORDINATOR]: 2 },
            lastMessage: { participantId: COORDINATOR, senderId: COORDINATOR, senderName: 'Nimal Perera', text: 'Call me', sentAt: '2026-12-11T08:00:00Z' },
          },
        ],
      },
    });
    get.mockResolvedValueOnce({
      data: [
        { userId: COORDINATOR, name: 'Nimal Perera', role: 'coordinator', detail: 'Coordinator', phone: null },
        { userId: 'cus-1', name: 'Ruwani Fernando', role: 'customer', detail: 'Customer', phone: null },
      ],
    });

    const [room] = await apiChatService.getRooms();

    expect(get).toHaveBeenLastCalledWith('/chat/rooms/ORD-1053/participants');
    expect(room).toMatchObject({ id: 'ORD-1053', tripId: 'TRP-2208', tripStatus: 'In progress', isReadOnly: false, unreadCount: 2 });
    expect(room.participants.map((p) => p.name)).toEqual(['Nimal Perera']);
    expect(room.lastMessage).toMatchObject({ senderId: COORDINATOR, text: 'Call me' });
  });

  it('sends with the clientMessageId, and the mockHub echo and seen event land on the same thread', async () => {
    post.mockResolvedValueOnce({ data: sent });
    const listener = jest.fn();
    apiChatService.onMessage(listener);

    const message = await apiChatService.sendMessage('ORD-1053', COORDINATOR, ' Leaving now ', 'cid-1');

    expect(post).toHaveBeenCalledWith(`/chat/rooms/ORD-1053/threads/${COORDINATOR}/messages`, { clientMessageId: 'cid-1', text: 'Leaving now' });
    expect(message).toMatchObject({ id: 'srv-1', clientMessageId: 'cid-1', threadId: `ORD-1053:${COORDINATOR}`, status: 'sent' });

    mockHub.handlers.get('MessageReceived')?.({ orderNumber: 'ORD-1053', threadId: 'srv-thread', participantId: COORDINATOR, message: sent });
    mockHub.handlers.get('MessagesSeen')?.({ orderNumber: 'ORD-1053', threadId: 'srv-thread', readerId: COORDINATOR, messageIds: ['srv-1', 'unknown'], seenAt: '' });

    expect(listener.mock.calls.map(([m]) => [m.clientMessageId, m.threadId, m.status])).toEqual([
      ['cid-1', `ORD-1053:${COORDINATOR}`, 'sent'],
      ['cid-1', `ORD-1053:${COORDINATOR}`, 'seen'],
    ]);
  });
});
