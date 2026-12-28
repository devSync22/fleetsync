import { useCallback, useEffect, useMemo, useState } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getNotifications, markAllRead, markRead } from '../services/notificationsApi'
import type { NotificationRole } from '../types'

/** The web gets no push, so the bell reloads this often (and whenever it is opened). */
const RELOAD_MS = 60_000

/** The signed-in user's notifications, marked read optimistically (rolled back if the call fails). */
export function useNotifications(role: NotificationRole) {
  const load = useCallback(() => getNotifications(role), [role])
  const { state, retry, reload } = useAsyncData(load)
  const [readLocally, setReadLocally] = useState<Set<string>>(() => new Set())

  useEffect(() => {
    const timer = setInterval(reload, RELOAD_MS)
    return () => clearInterval(timer)
  }, [reload])

  const items = useMemo(
    () => (state.status === 'success' ? state.data.items.map((n) => (readLocally.has(n.id) ? { ...n, unread: false } : n)) : []),
    [state, readLocally],
  )
  // The server counts every page; take off the ones read here that it doesn't know about yet.
  const readHereStillUnread = state.status === 'success' ? state.data.items.filter((n) => n.unread && readLocally.has(n.id)).length : 0
  const unreadCount = Math.max(0, (state.status === 'success' ? state.data.unreadCount : 0) - readHereStillUnread)

  const markAsRead = useCallback((ids: string[]) => {
    setReadLocally((previous) => new Set([...previous, ...ids]))
    markRead(ids).catch(() => setReadLocally((previous) => new Set([...previous].filter((id) => !ids.includes(id)))))
  }, [])

  const markAllAsRead = useCallback(() => {
    const ids = items.filter((n) => n.unread).map((n) => n.id)
    setReadLocally((previous) => new Set([...previous, ...ids]))
    markAllRead()
      // Also clears unread ones beyond the loaded page.
      .then(reload)
      .catch(() => setReadLocally((previous) => new Set([...previous].filter((id) => !ids.includes(id)))))
  }, [items, reload])

  return { state, retry, reload, items, unreadCount, markAsRead, markAllAsRead }
}
