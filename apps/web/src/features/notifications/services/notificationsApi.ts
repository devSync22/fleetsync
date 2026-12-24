import { fixMonth } from '@/lib/localTime'
import { apiClient } from '@/services/apiClient'
import type { AppNotification, NotificationKind, NotificationPage, NotificationRole } from '../types'

/*
 * The bell on the FleetSync API: GET /api/notifications (newest first, with the unread count) and
 * POST /api/notifications/read. The server sends a type and ids, never a web route, so the link is built here.
 * No live push on the web: the bell reloads when opened and every minute (notifications-module-plan.md §5).
 */

/** NotificationResponse. Types are kebab-case ("chat-message"). */
type ApiNotification = {
  id: string
  type: string
  title: string
  body: string
  data: { tripNumber?: string | null; orderNumber?: string | null; participantId?: string | null }
  createdAt: string
  readAt: string | null
}

// shortcut: the newest 50 only (no "load more" in the panel); the unread count still covers everything.
const PAGE_SIZE = 50

/** The page for a notification, for the routes this app has; null opens nothing (the item is just marked read). */
export function linkFor(type: string, data: ApiNotification['data'], role: NotificationRole): string | null {
  const order = data.orderNumber ? encodeURIComponent(data.orderNumber) : null
  const trip = data.tripNumber ? encodeURIComponent(data.tripNumber) : null
  const isTrip = type === 'trip-started' || type === 'trip-updated' || type === 'trip-cancelled'

  if (type === 'chat-message' && order && (role === 'coordinator' || role === 'customer')) {
    return `/${role}/chat/${order}${data.participantId ? `?with=${encodeURIComponent(data.participantId)}` : ''}`
  }
  if (role === 'coordinator') {
    if (type === 'new-order' && order) return `/coordinator/orders/${order}`
    // Paid: the next step is creating the trip.
    if (type === 'payment' || type === 'payment-received') return '/coordinator/trips/new'
    if (type === 'vehicle-issue') return '/coordinator/availability'
    if (type === 'mail') return '/coordinator/mail'
    if (isTrip && trip) return `/coordinator/trips/${trip}`
  }
  if (role === 'customer') {
    if (type === 'quotation' && order) return `/customer/quotations/${order}`
    if (type.startsWith('payment')) return '/customer/payments'
    if (isTrip && order) return `/customer/orders/${order}`
  }
  return null
}

const startOfDay = (date: Date) => new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime()

function toNotification(n: ApiNotification, role: NotificationRole, now: Date): AppNotification {
  const created = new Date(n.createdAt)
  const days = Math.round((startOfDay(now) - startOfDay(created)) / 86_400_000)
  return {
    id: n.id,
    // An unknown type gets the bell's fallback icon.
    kind: n.type as NotificationKind,
    title: n.title,
    message: n.body,
    timeLabel:
      days === 0
        ? created.toTimeString().slice(0, 5)
        : days === 1
          ? 'Yesterday'
          : fixMonth(created.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })),
    group: days === 0 ? 'today' : 'earlier',
    unread: n.readAt === null,
    to: linkFor(n.type, n.data, role),
  }
}

/** The signed-in user's notifications (the API reads the user from the token; `role` only picks the links). */
export async function getNotifications(role: NotificationRole): Promise<NotificationPage> {
  const { data } = await apiClient.get<{ items: ApiNotification[]; unreadCount: number }>('/notifications', {
    params: { pageSize: PAGE_SIZE },
  })
  const now = new Date()
  return { items: data.items.map((n) => toNotification(n, role, now)), unreadCount: data.unreadCount }
}

/** 1–100 ids per call; ids that aren't the user's are ignored by the server. */
export async function markRead(ids: string[]): Promise<void> {
  await apiClient.post('/notifications/read', { ids })
}

/** Every unread notification, also those not loaded in the panel. */
export async function markAllRead(): Promise<void> {
  await apiClient.post('/notifications/read', { all: true })
}
