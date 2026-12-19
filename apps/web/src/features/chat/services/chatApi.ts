import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr'
import { statusMeta, type DomainStatus } from '@/components/shared/statusTones'
import { apiClient, getFreshAccessToken } from '@/services/apiClient'
import { canMessage } from '../permissions'
import type { ChatEvent, ChatMessage, ChatPerson, ChatRole, ChatRoom, ChatService, ChatViewer } from '../types'

/*
 * Chat on the FleetSync API: REST under /api/chat for reads and writes, and the SignalR hub /api/chat/hub for
 * live events (server → client only: MessageReceived, MessagesSeen, RoomUpdated). Tests use mocks/chatServiceMock.ts instead.
 */

/** ChatRoomResponse. */
type ApiRoom = {
  orderNumber: string
  tripNumber: string | null
  customerName: string
  route: string
  orderStatus: string
  tripStatus: string | null
  unreadCount: number
  lastMessage: { participantId: string; senderId: string | null; senderName: string; text: string; sentAt: string } | null
}
/** ChatParticipantResponse. `phone` is only sent to a coordinator. */
type ApiParticipant = { userId: string; name: string; role: ChatRole; detail: string; phone: string | null }
/** ChatMessageResponse. `senderId` is null for trip events. */
type ApiMessage = {
  id: string
  clientMessageId: string | null
  senderId: string | null
  text: string
  sentAt: string
  status: 'sent' | 'seen'
}
/** Hub events. `participantId` / `readerId` is the other person, from the receiver's side. */
type MessageReceivedEvent = { orderNumber: string; participantId: string; message: ApiMessage }
type MessagesSeenEvent = { orderNumber: string; readerId: string; messageIds: string[] }
type RoomUpdatedEvent = { orderNumber: string }

// shortcut: the latest 100 rooms / messages (the server's page maximum); add paging with `page` / `before=` when lists grow.
const PAGE_SIZE = 100

/** "Nimal Perera" → "NP". */
const initialsOf = (name: string) => name.split(/\s+/).filter(Boolean).map((part, i, all) => (i === 0 || i === all.length - 1 ? part[0] : '')).join('').toUpperCase()

const roomPath = (orderId: string) => `/chat/rooms/${encodeURIComponent(orderId)}`
const threadPath = (orderId: string, personId: string) => `${roomPath(orderId)}/threads/${encodeURIComponent(personId)}`

/** The trip's status once there is a trip, else the order's; a value the app doesn't know yet shows as Pending. */
function statusOf(room: ApiRoom): DomainStatus {
  const status = room.tripStatus ?? room.orderStatus
  return status in statusMeta ? (status as DomainStatus) : 'pending'
}

function toRoom(room: ApiRoom): ChatRoom {
  const last = room.lastMessage
  return {
    orderId: room.orderNumber,
    tripId: room.tripNumber,
    customerName: room.customerName,
    // Empty until a contract gives the order's cities to chat (DI-45).
    route: room.route || 'Route not available yet',
    status: statusOf(room),
    unread: room.unreadCount,
    lastMessage: last && {
      withId: last.participantId,
      senderId: last.senderId ?? '',
      senderName: last.senderName,
      text: last.text,
      sentAt: last.sentAt,
    },
  }
}

function toMessage(message: ApiMessage): ChatMessage {
  return {
    id: message.id,
    clientMessageId: message.clientMessageId ?? undefined,
    senderId: message.senderId ?? '',
    text: message.text,
    sentAt: message.sentAt,
    status: message.status,
  }
}

export function createChatService(viewer: ChatViewer): ChatService {
  let connection: HubConnection | null = null
  const listeners = new Set<(event: ChatEvent) => void>()
  const roomListeners = new Set<(orderId: string) => void>()
  /** Messages seen so far by id, so a MessagesSeen event (ids only) can be passed on as full messages. */
  const known = new Map<string, ChatEvent>()

  function remember(event: ChatEvent) {
    known.set(event.message.id, event)
    return event.message
  }

  function emit(event: ChatEvent) {
    remember(event)
    listeners.forEach((listener) => listener(event))
  }

  return {
    async connect() {
      const hub = new HubConnectionBuilder()
        // The hub reads the token from ?access_token= (browsers can't set headers on WebSockets).
        .withUrl(`${apiClient.defaults.baseURL}/chat/hub`, { accessTokenFactory: async () => (await getFreshAccessToken()) ?? '' })
        .withAutomaticReconnect()
        .build()
      hub.on('MessageReceived', (event: MessageReceivedEvent) =>
        emit({ orderId: event.orderNumber, withId: event.participantId, message: toMessage(event.message) }),
      )
      hub.on('MessagesSeen', (event: MessagesSeenEvent) => {
        for (const id of event.messageIds) {
          const seen = known.get(id)
          if (seen) emit({ ...seen, message: { ...seen.message, status: 'seen' } })
        }
      })
      hub.on('RoomUpdated', (event: RoomUpdatedEvent) => roomListeners.forEach((listener) => listener(event.orderNumber)))
      connection = hub
      // Live updates are extra: the page still works over REST if the hub can't connect.
      await hub.start().catch(() => undefined)
    },

    disconnect() {
      void connection?.stop()
      connection = null
      known.clear()
    },

    async getRooms() {
      const { data } = await apiClient.get<{ items: ApiRoom[] }>('/chat/rooms', { params: { pageSize: PAGE_SIZE } })
      return data.items.map(toRoom)
    },

    async getParticipants(orderId) {
      const { data } = await apiClient.get<ApiParticipant[]>(`${roomPath(orderId)}/participants`)
      // The server already filters; the app's rule is kept as a second check.
      return data
        .filter((p) => canMessage(viewer.role, p.role))
        .map((p): ChatPerson => ({ id: p.userId, role: p.role, name: p.name, initials: initialsOf(p.name), detail: p.detail, phone: p.phone }))
    },

    async getThread(orderId, personId) {
      const { data } = await apiClient.get<{ items: ApiMessage[] }>(`${threadPath(orderId, personId)}/messages`, {
        params: { pageSize: PAGE_SIZE },
      })
      return data.items.map((m) => remember({ orderId, withId: personId, message: toMessage(m) }))
    },

    async sendMessage(orderId, personId, text, clientMessageId) {
      // 201 new, or 200 with the stored message when this clientMessageId was already used (a safe retry).
      const { data } = await apiClient.post<ApiMessage>(`${threadPath(orderId, personId)}/messages`, {
        clientMessageId,
        text: text.trim(),
      })
      return remember({ orderId, withId: personId, message: toMessage(data) })
    },

    async markSeen(orderId, personId) {
      await apiClient.post(`${threadPath(orderId, personId)}/seen`)
    },

    onMessage(listener) {
      listeners.add(listener)
      return () => {
        listeners.delete(listener)
      }
    },

    onRoomUpdated(listener) {
      roomListeners.add(listener)
      return () => {
        roomListeners.delete(listener)
      }
    },
  }
}
