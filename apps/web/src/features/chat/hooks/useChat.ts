import { useCallback, useEffect, useMemo, useState } from 'react'
import { useAsyncData, type AsyncState } from '@/hooks/useAsyncData'
import { ApiError } from '@/services/apiClient'
import { createChatService } from '../services/chatApi'
import type { ChatMessage, ChatViewer } from '../types'

/** What the URL asks for: `/:orderId` (or the older `?order=` / `?trip=`) and `?with=<personId>`. */
export type ChatSelection = { orderId: string | null; tripId: string | null; withId: string | null }

type LiveMessage = ChatMessage & { thread: string }

const threadKey = (orderId: string, personId: string) => `${orderId}:${personId}`

/** Refusals a retry can't fix: the person left the order, the room closed, or no coordinator yet. */
const REFUSED = ['chat.participant_not_allowed', 'chat.room_closed', 'chat.no_coordinator']

/** A keyed load counts as loading while it still holds the previous key's data. */
function current<T>(state: AsyncState<{ key: string; data: T }>, key: string | null): AsyncState<T> {
  if (state.status !== 'success') return state
  return state.data.key === key ? { status: 'success', data: state.data.data } : { status: 'loading' }
}

/**
 * Order rooms, the people the viewer may message in the open room, and the open 1-to-1 thread.
 * Sending is optimistic (sending → sent → seen, or failed with retry); live events come from onMessage.
 */
export function useChat({ id: viewerId, role }: ChatViewer, selection: ChatSelection) {
  const service = useMemo(() => createChatService({ id: viewerId, role }), [viewerId, role])

  // The live connection lives as long as the page (leaving it or signing out closes it).
  useEffect(() => {
    void service.connect()
    return () => service.disconnect()
  }, [service])
  /** Why the server refused the last send. */
  const [sendError, setSendError] = useState<string | null>(null)

  // Rooms: first load drives loading/error; later refreshes replace the list quietly.
  const loadRooms = useCallback(() => service.getRooms(), [service])
  const { state: roomsState, retry: retryRooms } = useAsyncData(loadRooms)
  const [refreshed, setRefreshed] = useState<Awaited<ReturnType<typeof loadRooms>> | null>(null)
  const refreshRooms = useCallback(() => {
    service.getRooms().then(setRefreshed).catch(() => {})
  }, [service])
  const rooms = refreshed ?? (roomsState.status === 'success' ? roomsState.data : null)

  const room =
    rooms?.find((r) => r.orderId === selection.orderId) ??
    rooms?.find((r) => selection.tripId !== null && r.tripId === selection.tripId) ??
    rooms?.[0] ??
    null
  const orderId = room?.orderId ?? null

  // People the viewer may message in this room.
  const loadPeople = useCallback(
    async () => ({ key: orderId ?? '', data: orderId ? await service.getParticipants(orderId) : [] }),
    [service, orderId],
  )
  const peopleAsync = useAsyncData(loadPeople)
  const reloadPeople = peopleAsync.reload
  const people = current(peopleAsync.state, orderId ?? '')
  const list = people.status === 'success' ? people.data : []
  // Default to whoever the viewer last talked to, from the first load so a live message can't switch threads.
  const firstLoad = roomsState.status === 'success' ? roomsState.data.find((r) => r.orderId === orderId) : undefined
  const person =
    list.find((p) => p.id === selection.withId) ?? list.find((p) => p.id === firstLoad?.lastMessage?.withId) ?? list[0] ?? null
  const personId = person?.id ?? null
  const key = orderId && personId ? threadKey(orderId, personId) : null

  // The open thread, plus messages sent or received live in this session.
  const loadThread = useCallback(
    async () => ({ key: key ?? '', data: orderId && personId ? await service.getThread(orderId, personId) : [] }),
    [service, key, orderId, personId],
  )
  const threadAsync = useAsyncData(loadThread)
  const thread = current(threadAsync.state, key ?? '')
  const [live, setLive] = useState<Record<string, LiveMessage>>({})

  const messages = useMemo(() => {
    if (thread.status !== 'success') return []
    // Keyed by clientMessageId, so the optimistic copy, the POST answer and the hub echo are one message.
    const keyOf = (m: ChatMessage) => m.clientMessageId ?? m.id
    const byKey = new Map<string, ChatMessage>(thread.data.map((m) => [keyOf(m), m]))
    for (const m of Object.values(live)) {
      if (m.thread !== key) continue
      // A late "sent" never undoes "seen".
      const before = byKey.get(keyOf(m))
      byKey.set(keyOf(m), before?.status === 'seen' ? { ...m, status: 'seen' } : m)
    }
    return [...byKey.values()].sort((a, b) => a.sentAt.localeCompare(b.sentAt))
  }, [thread, live, key])

  // Opening a thread marks the other person's messages as seen.
  const threadLoaded = thread.status === 'success'
  useEffect(() => {
    if (!threadLoaded || !orderId || !personId) return
    service.markSeen(orderId, personId).then(refreshRooms, () => {})
  }, [service, threadLoaded, orderId, personId, refreshRooms])

  // Live events: new messages and status changes; a message arriving in the open thread is seen at once.
  useEffect(
    () =>
      service.onMessage(({ orderId: eventOrder, withId, message }) => {
        setLive((previous) => ({ ...previous, [message.id]: { ...message, thread: threadKey(eventOrder, withId) } }))
        if (eventOrder === orderId && withId === personId && message.senderId === withId && message.status !== 'seen') {
          void service.markSeen(eventOrder, withId)
        }
        refreshRooms()
      }),
    [service, orderId, personId, refreshRooms],
  )

  // The room's status or people changed (e.g. the trip finished): the room list shows the new status and the
  // people panel drops anyone no longer on the order, without a page reload.
  useEffect(
    () =>
      service.onRoomUpdated((updated) => {
        refreshRooms()
        if (updated === orderId) reloadPeople()
      }),
    [service, orderId, refreshRooms, reloadPeople],
  )

  const deliver = useCallback(
    (tempId: string, toOrder: string, toPerson: string, text: string) => {
      setSendError(null)
      service
        .sendMessage(toOrder, toPerson, text, tempId)
        .then((sent) => {
          setLive((previous) => {
            const next = { ...previous }
            delete next[tempId]
            next[sent.id] = { ...sent, thread: threadKey(toOrder, toPerson) }
            return next
          })
          refreshRooms()
        })
        .catch((error: unknown) => {
          setLive((previous) => ({ ...previous, [tempId]: { ...previous[tempId], status: 'failed' } }))
          if (error instanceof ApiError && REFUSED.includes(error.errorCode)) {
            setSendError(error.message)
            // The reload drops the person, or shows the room as finished.
            refreshRooms()
            reloadPeople()
          }
        })
    },
    [service, refreshRooms, reloadPeople],
  )

  const send = useCallback(
    (text: string) => {
      if (!orderId || !personId || !text.trim()) return
      // The optimistic id doubles as the clientMessageId the server de-duplicates on.
      const tempId = crypto.randomUUID()
      const message: LiveMessage = {
        id: tempId,
        clientMessageId: tempId,
        senderId: viewerId,
        text: text.trim(),
        sentAt: new Date().toISOString(),
        status: 'sending',
        thread: threadKey(orderId, personId),
      }
      setLive((previous) => ({ ...previous, [tempId]: message }))
      deliver(tempId, orderId, personId, message.text)
    },
    [orderId, personId, viewerId, deliver],
  )

  const retrySend = useCallback(
    (message: ChatMessage) => {
      if (!orderId || !personId) return
      setLive((previous) => ({ ...previous, [message.id]: { ...previous[message.id], status: 'sending' } }))
      deliver(message.id, orderId, personId, message.text)
    },
    [orderId, personId, deliver],
  )

  return {
    roomsState,
    retryRooms,
    rooms,
    room,
    people,
    retryPeople: peopleAsync.retry,
    person,
    thread: thread.status === 'success' ? ({ status: 'success', data: messages } as const) : thread,
    retryThread: threadAsync.retry,
    send,
    retrySend,
    sendError,
  }
}
