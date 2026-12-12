import { afterEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { getNotifications, linkFor, markAllRead } from './notificationsApi'

vi.mock('@/services/apiClient', () => ({ apiClient: { get: vi.fn(), post: vi.fn() } }))

afterEach(() => vi.useRealTimers())

describe('notificationsApi', () => {
  it('maps the API page to the bell: kind, today/earlier, unread, link and the server’s unread count', async () => {
    vi.useFakeTimers({ now: new Date(2026, 11, 11, 15, 0), toFake: ['Date'] })
    vi.mocked(apiClient.get).mockResolvedValueOnce({
      data: {
        items: [
          {
            id: 'n-1',
            type: 'chat-message',
            title: 'New message from Nimal Perera',
            body: 'Please call me.',
            data: { orderNumber: 'ORD-1053', participantId: 'p-1' },
            createdAt: new Date(2026, 11, 11, 10, 42).toISOString(),
            readAt: null,
          },
          {
            id: 'n-2',
            type: 'trip-started',
            title: 'Trip started',
            body: 'TRP-2208 is on its way.',
            data: { tripNumber: 'TRP-2208', orderNumber: 'ORD-1053' },
            createdAt: new Date(2026, 11, 10, 9, 0).toISOString(),
            readAt: new Date(2026, 11, 10, 9, 5).toISOString(),
          },
        ],
        unreadCount: 7,
      },
    })

    const page = await getNotifications('coordinator')

    expect(apiClient.get).toHaveBeenCalledWith('/notifications', { params: { pageSize: 50 } })
    expect(page.unreadCount).toBe(7)
    expect(page.items).toEqual([
      expect.objectContaining({ kind: 'chat-message', timeLabel: '10:42', group: 'today', unread: true, to: '/coordinator/chat/ORD-1053?with=p-1' }),
      expect.objectContaining({ kind: 'trip-started', timeLabel: 'Yesterday', group: 'earlier', unread: false, to: '/coordinator/trips/TRP-2208' }),
    ])
  })

  it('links only to pages the role has', () => {
    expect(linkFor('trip-updated', { orderNumber: 'ORD-1040', tripNumber: 'TRP-2201' }, 'customer')).toBe('/customer/orders/ORD-1040')
    expect(linkFor('quotation', { orderNumber: 'ORD-1049' }, 'customer')).toBe('/customer/quotations/ORD-1049')
    expect(linkFor('chat-message', { orderNumber: 'ORD-1053' }, 'admin')).toBeNull()
    // Chat: both chat roles land on their own chat route, in the sender's thread.
    expect(linkFor('chat-message', { orderNumber: 'ORD-DEV-1001', participantId: 'p-2' }, 'customer')).toBe('/customer/chat/ORD-DEV-1001?with=p-2')
    expect(linkFor('chat-message', { orderNumber: 'ORD-DEV-1001' }, 'coordinator')).toBe('/coordinator/chat/ORD-DEV-1001')
    expect(linkFor('chat-message', { participantId: 'p-2' }, 'coordinator')).toBeNull()
    expect(linkFor('utilisation', {}, 'owner')).toBeNull()
  })

  it('marks everything read with all = true', async () => {
    vi.mocked(apiClient.post).mockResolvedValueOnce({})
    await markAllRead()
    expect(apiClient.post).toHaveBeenCalledWith('/notifications/read', { all: true })
  })
})
