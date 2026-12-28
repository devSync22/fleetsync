export type NotificationRole = 'coordinator' | 'customer' | 'admin' | 'owner'

export type NotificationKind =
  | 'new-order'
  | 'payment'
  | 'vehicle-issue'
  | 'trip-updated'
  | 'mail'
  | 'quotation'
  | 'trip-started'
  | 'chat-message'
  | 'payment-received'
  | 'account-application'
  | 'profile-change'
  | 'licence-expiring'
  | 'document-uploaded'
  | 'security'
  | 'service-overdue'
  | 'payment-overdue'
  | 'trip-cancelled'
  | 'utilisation'

export type AppNotification = {
  id: string
  kind: NotificationKind
  title: string
  message: string
  timeLabel: string
  group: 'today' | 'earlier'
  unread: boolean
  /** Where clicking the notification takes the user; null when the app has no page for it yet. */
  to: string | null
}

/** One page of the bell: newest first, plus the unread count across all pages. */
export type NotificationPage = { items: AppNotification[]; unreadCount: number }
