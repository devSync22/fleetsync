import type { Paged } from '@/lib/paging'

export type AuditResult = 'success' | 'failed'

/** What an event is about, as the API groups actions (see AuditCategories in the Auth module). */
export type AuditCategory = 'sign-in' | 'applications' | 'accounts' | 'profile-changes' | 'other'

export type AuditEvent = {
  /** The API id (a GUID). Also the `?event=` value in the URL. */
  eventId: string
  /** ISO timestamp. */
  at: string
  /** Who did it: their name, or "System" when nobody was signed in (e.g. a failed sign-in). */
  userName: string
  /** "Fleet Administrator", "Customer"…, or "Not signed in". */
  userRole: string
  /** Signed-in user's id; null for System events. */
  userId: string | null
  /** Readable action, e.g. "Signed in", "Approved an application". */
  action: string
  /** The raw action code, e.g. "LOGIN_FAILED" (for search and export). */
  actionCode: string
  category: AuditCategory
  /** Affected record id (a user, application or change request id), or an email for unknown accounts. */
  record: string
  /** The account's name, when the event is about an account. */
  recordLabel: string | null
  /** Linked user account, for "View user". */
  recordUserId: string | null
  result: AuditResult
  /** Free-text details the API recorded (e.g. a rejection reason). */
  details: string | null
  ipAddress: string | null
}

export type AuditPeriod = 'today' | '24h' | '7d' | '30d'

export type AuditQuery = {
  search: string
  period: AuditPeriod
  /** A user id, or 'all'. */
  user: string
  module: AuditCategory | 'all'
  result: AuditResult | 'all'
  page: number
}

/** One option of the "User" filter. */
export type AuditUserOption = { id: string; name: string }

export type AuditPage = Paged<AuditEvent> & {
  /** Accounts for the "All users" filter. */
  users: AuditUserOption[]
}

export type ExportRequest = {
  /** yyyy-mm-dd, local days, inclusive. */
  from: string
  to: string
  includeIpAddress: boolean
  filters: Omit<AuditQuery, 'page' | 'period' | 'search'>
}
