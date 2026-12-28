import { ApiError } from '@/services/apiClient'
import { notificationsMock } from './notificationsMock'
import type { NotificationPage, NotificationRole } from '../types'

/*
 * In-memory test double for services/notificationsApi.ts. Tests swap it in with
 *   vi.mock('../services/notificationsApi', () => import('../mocks/notificationsApiMock'))
 * Add `mock=empty` or `mock=error` to the URL query to get those states.
 */

const readIds = new Set<string>()

function mockMode() {
  return import.meta.env.DEV ? new URLSearchParams(window.location.search).get('mock') : null
}

let allRead = false

export async function getNotifications(role: NotificationRole): Promise<NotificationPage> {
  await new Promise((resolve) => setTimeout(resolve, 300))
  if (mockMode() === 'error') throw new ApiError('Couldn’t load notifications. Try again.')
  if (mockMode() === 'empty') return { items: [], unreadCount: 0 }
  const items = notificationsMock[role].map((n) => (allRead || readIds.has(n.id) ? { ...n, unread: false } : n))
  return { items, unreadCount: items.filter((n) => n.unread).length }
}

export async function markRead(ids: string[]): Promise<void> {
  ids.forEach((id) => readIds.add(id))
}

export async function markAllRead(): Promise<void> {
  allRead = true
}

// Tests only: clears read state so each test starts from the mock data.
export function resetNotificationsMockForTests() {
  readIds.clear()
  allRead = false
}
