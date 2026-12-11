import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr';

import type { TripStatus } from '@/features/trips';
import { ApiError, apiClient, getFreshAccessToken } from '@/services/apiClient';

import { canMessage } from '../permissions';
import type { ChatRole, ChatRoom, ChatService, ChatUser, Message, Participant } from '../types';

/**
 * The chat service on the FleetSync API: REST under /api/chat for reads and writes, and the SignalR hub
 * /api/chat/hub for live events (server → client only: MessageReceived, MessagesSeen).
 *
 * Thread ids: the app uses `<orderNumber>:<otherPersonId>` instead of the server's thread id, because an empty
 * thread has no server id yet and every event names the other person anyway.
 */

/** ChatRoomResponse. */
type ApiRoom = {
  orderNumber: string;
  tripNumber: string | null;
  customerName: string;
  route: string;
  tripStatus: string | null;
  isReadOnly: boolean;
  unreadCount: number;
  threadUnread: Record<string, number>;
  lastMessage: { senderId: string | null; text: string; sentAt: string } | null;
};
/** ChatParticipantResponse. */
type ApiParticipant = { userId: string; name: string; role: ChatRole; detail: string };
/** ChatMessageResponse. `senderId` is null for trip events. */
type ApiMessage = {
  id: string;
  clientMessageId: string | null;
  orderNumber: string;
  senderId: string | null;
  kind: 'text' | 'event';
  text: string;
  sentAt: string;
  status: 'sent' | 'seen';
};
/** Hub events. `participantId` / `readerId` is the other person, from the receiver's side. */
type MessageReceivedEvent = { participantId: string; message: ApiMessage };
type MessagesSeenEvent = { messageIds: string[] };

const TRIP_STATUSES: Record<string, TripStatus> = {
  draft: 'Assigned',
  assigned: 'Assigned',
  'in-progress': 'In progress',
  completed: 'Completed',
  cancelled: 'Cancelled',
};

// shortcut: the latest 100 messages only (the server's page maximum); add "load earlier" with `before=` when threads grow.
const PAGE_SIZE = 100;

const threadKey = (orderNumber: string, otherId: string) => `${orderNumber}:${otherId}`;
const threadPath = (orderNumber: string, participantId: string) =>
  `/chat/rooms/${encodeURIComponent(orderNumber)}/threads/${encodeURIComponent(participantId)}`;

let user: ChatUser | null = null;
let connection: HubConnection | null = null;
/** Messages seen so far by server id, so a MessagesSeen event (ids only) can be passed on as full messages. */
const known = new Map<string, Message>();
const messageListeners = new Set<(message: Message) => void>();
const reconnectListeners = new Set<() => void>();

function toMessage(message: ApiMessage, otherId: string): Message {
  const mapped: Message = {
    id: message.id,
    clientMessageId: message.clientMessageId ?? undefined,
    roomId: message.orderNumber,
    threadId: threadKey(message.orderNumber, otherId),
    senderId: message.senderId ?? '',
    text: message.text,
    sentAt: message.sentAt,
    status: message.status,
    ...(message.kind === 'event' ? { kind: 'event' as const } : {}),
  };
  known.set(mapped.id, mapped);
  return mapped;
}

function emit(message: Message) {
  messageListeners.forEach((listener) => listener(message));
}

function signedIn(): ChatUser {
  if (!user) throw new ApiError('Chat is not connected.');
  return user;
}

async function getParticipants(orderNumber: string): Promise<Participant[]> {
  const { role } = signedIn();
  const { data } = await apiClient.get<ApiParticipant[]>(`/chat/rooms/${encodeURIComponent(orderNumber)}/participants`);
  // The server already filters; the app's rule is kept as a second check.
  return data
    .filter((person) => canMessage(role, person.role))
    .map((person) => ({ id: person.userId, name: person.name, role: person.role, subtitle: person.detail }));
}

function toRoom(room: ApiRoom, participants: Participant[]): ChatRoom {
  const last = room.lastMessage;
  return {
    id: room.orderNumber,
    orderId: room.orderNumber,
    tripId: room.tripNumber ?? '',
    customerName: room.customerName,
    route: room.route,
    tripStatus: TRIP_STATUSES[room.tripStatus ?? ''] ?? 'Assigned',
    isReadOnly: room.isReadOnly,
    participants,
    unreadCount: room.unreadCount,
    threadUnread: room.threadUnread,
    // The list only needs who sent it, the text and the time.
    lastMessage: last && {
      id: `last-${room.orderNumber}`,
      roomId: room.orderNumber,
      threadId: '',
      senderId: last.senderId ?? '',
      text: last.text,
      sentAt: last.sentAt,
      status: 'sent',
      ...(last.senderId ? {} : { kind: 'event' as const }),
    },
  };
}

export const apiChatService: ChatService = {
  async connect(nextUser) {
    user = nextUser;
    const hub = new HubConnectionBuilder()
      // The hub reads the token from ?access_token= (browsers and RN can't set headers on WebSockets).
      .withUrl(`${apiClient.defaults.baseURL}/chat/hub`, { accessTokenFactory: async () => (await getFreshAccessToken()) ?? '' })
      .withAutomaticReconnect()
      .build();
    hub.on('MessageReceived', (event: MessageReceivedEvent) => emit(toMessage(event.message, event.participantId)));
    hub.on('MessagesSeen', (event: MessagesSeenEvent) => {
      for (const id of event.messageIds) {
        const message = known.get(id);
        if (!message) continue;
        const seen = { ...message, status: 'seen' as const };
        known.set(id, seen);
        emit(seen);
      }
    });
    hub.onreconnected(() => reconnectListeners.forEach((listener) => listener()));
    connection = hub;
    try {
      await hub.start();
    } catch {
      throw new ApiError('Check your connection and try again.');
    }
  },

  disconnect() {
    connection?.stop().catch(() => undefined);
    connection = null;
    user = null;
    known.clear();
  },

  async getRooms() {
    signedIn();
    const { data } = await apiClient.get<{ items: ApiRoom[] }>('/chat/rooms', { params: { pageSize: PAGE_SIZE } });
    // shortcut: one participants request per room (N+1); fine for a driver's few rooms, ask the API to embed them if lists grow.
    return Promise.all(data.items.map(async (room) => toRoom(room, await getParticipants(room.orderNumber))));
  },

  async getThread(roomId, participantId) {
    signedIn();
    const { data } = await apiClient.get<{ items: ApiMessage[] }>(`${threadPath(roomId, participantId)}/messages`, {
      params: { pageSize: PAGE_SIZE },
    });
    return { threadId: threadKey(roomId, participantId), messages: data.items.map((m) => toMessage(m, participantId)) };
  },

  async sendMessage(roomId, participantId, text, clientId) {
    signedIn();
    // 201 new, or 200 with the stored message when this clientMessageId was already used (a safe retry).
    const { data } = await apiClient.post<ApiMessage>(`${threadPath(roomId, participantId)}/messages`, {
      clientMessageId: clientId,
      text: text.trim(),
    });
    return toMessage(data, participantId);
  },

  async markSeen(roomId, participantId) {
    signedIn();
    await apiClient.post(`${threadPath(roomId, participantId)}/seen`);
  },

  onMessage(listener) {
    messageListeners.add(listener);
    return () => {
      messageListeners.delete(listener);
    };
  },

  onReconnected(listener) {
    reconnectListeners.add(listener);
    return () => {
      reconnectListeners.delete(listener);
    };
  },
};

