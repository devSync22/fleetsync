import { downloadCsv } from '@/lib/csv'
import { apiClient } from '@/services/apiClient'
import { actionLabels, roleLabels } from '@/lib/accountLabels'
import { categoryLabels } from '../labels'
import type { AuditCategory, AuditEvent, AuditPage, AuditPeriod, AuditQuery, AuditUserOption, ExportRequest } from '../types'

/*
 * Audit log, from the Auth module (Fleet Administrator and read-only Fleet Owner):
 *   GET /auth/audit-log?userId&category&result&from&to&search&page&pageSize   newest first
 *   GET /auth/audit-log/{id}                                                   one event
 *   GET /auth/users?pageSize=100                                               names for the User filter
 * The log is read-only. The export is a CSV built in the browser from the same filters; the API
 * has no server-side export (PDF / Excel) yet.
 */

/** The log shows 10 events per page ("Showing 1–10 of 1,284 events today"). */
export const AUDIT_PAGE_SIZE = 10
/** The API's largest page size, used when the export collects every matching event. */
const API_PAGE_SIZE = 100

// ---- API shapes -----------------------------------------------------------------

export type ApiAuditEntry = {
  id: string
  occurredAt: string
  action: string
  category: AuditCategory
  succeeded: boolean
  entityType: string
  entityId: string | null
  userId: string | null
  userFullName: string | null
  userEmail: string | null
  userRole: string | null
  subjectUserId: string | null
  subjectName: string | null
  details: string | null
  ipAddress: string | null
}

type ApiPaged<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

type ApiUser = { id: string; fullName: string }

// ---- Mapping --------------------------------------------------------------------

export function toAuditEvent(e: ApiAuditEntry): AuditEvent {
  return {
    eventId: e.id,
    at: e.occurredAt,
    // Nobody is signed in for e.g. a failed sign-in with an unknown email.
    userName: e.userFullName ?? (e.userId ? 'Deleted user' : 'System'),
    userRole: e.userRole ? (roleLabels[e.userRole] ?? e.userRole) : 'Not signed in',
    userId: e.userId,
    action: actionLabels[e.action] ?? e.action,
    actionCode: e.action,
    category: e.category,
    record: e.entityId ?? e.entityType,
    recordLabel: e.subjectName,
    recordUserId: e.subjectUserId,
    result: e.succeeded ? 'success' : 'failed',
    details: e.details,
    ipAddress: e.ipAddress,
  }
}

const DAY_MS = 24 * 60 * 60 * 1000

/** Earliest timestamp included by a period filter. */
function periodStart(period: AuditPeriod, now = new Date()): Date {
  if (period === 'today') {
    const start = new Date(now)
    start.setHours(0, 0, 0, 0)
    return start
  }
  const days = period === '24h' ? 1 : period === '7d' ? 7 : 30
  return new Date(now.getTime() - days * DAY_MS)
}

/** The page filters as API query parameters ('all' means no filter). */
function filterParams(filters: Pick<AuditQuery, 'user' | 'module' | 'result'>) {
  return {
    userId: filters.user === 'all' ? undefined : filters.user,
    category: filters.module === 'all' ? undefined : filters.module,
    result: filters.result === 'all' ? undefined : filters.result,
  }
}

// ---- Calls ----------------------------------------------------------------------

/** Accounts for the "User" filter (the first 100 by name). */
async function getUserOptions(): Promise<AuditUserOption[]> {
  const { data } = await apiClient.get<ApiPaged<ApiUser>>('/auth/users', { params: { page: 1, pageSize: API_PAGE_SIZE } })
  return data.items.map((u) => ({ id: u.id, name: u.fullName }))
}

export async function getAuditLog(query: AuditQuery): Promise<AuditPage> {
  const [{ data }, users] = await Promise.all([
    apiClient.get<ApiPaged<ApiAuditEntry>>('/auth/audit-log', {
      params: {
        ...filterParams(query),
        from: periodStart(query.period).toISOString(),
        search: query.search.trim() || undefined,
        page: query.page,
        pageSize: AUDIT_PAGE_SIZE,
      },
    }),
    getUserOptions(),
  ])
  return {
    items: data.items.map(toAuditEvent),
    total: data.totalCount,
    page: data.page,
    pageSize: data.pageSize,
    pageCount: Math.max(1, Math.ceil(data.totalCount / data.pageSize)),
    users,
  }
}

export async function getAuditEvent(eventId: string): Promise<AuditEvent> {
  const { data } = await apiClient.get<ApiAuditEntry>(`/auth/audit-log/${encodeURIComponent(eventId)}`)
  return toAuditEvent(data)
}

/** The export's date range as API parameters (local days, inclusive). */
function rangeParams(request: Pick<ExportRequest, 'from' | 'to'>) {
  return {
    from: new Date(`${request.from}T00:00:00`).toISOString(),
    to: new Date(`${request.to}T23:59:59.999`).toISOString(),
  }
}

/** How many events an export would contain (shown in the dialog before downloading). */
export async function countForExport(request: Omit<ExportRequest, 'includeIpAddress'>): Promise<number> {
  const { data } = await apiClient.get<ApiPaged<ApiAuditEntry>>('/auth/audit-log', {
    params: { ...filterParams(request.filters), ...rangeParams(request), page: 1, pageSize: 1 },
  })
  return data.totalCount
}

export function exportFileName(request: Pick<ExportRequest, 'from' | 'to'>) {
  return `audit-report_${request.from}_to_${request.to}.csv`
}

/** Collects every matching event (100 per request) and downloads them as a CSV file. */
export async function exportAuditLog(request: ExportRequest): Promise<{ count: number }> {
  const events: AuditEvent[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiPaged<ApiAuditEntry>>('/auth/audit-log', {
      params: { ...filterParams(request.filters), ...rangeParams(request), page, pageSize: API_PAGE_SIZE },
    })
    events.push(...data.items.map(toAuditEvent))
    if (data.items.length === 0 || page * API_PAGE_SIZE >= data.totalCount) break
  }

  const header = ['Event ID', 'Time', 'User', 'Role', 'Action', 'Action code', 'Module', 'Record', 'Account', 'Result', 'Details']
  if (request.includeIpAddress) header.push('IP address')
  downloadCsv(
    exportFileName(request),
    header,
    events.map((e) => [
      e.eventId,
      new Date(e.at).toLocaleString('en-GB'),
      e.userName,
      e.userRole,
      e.action,
      e.actionCode,
      categoryLabels[e.category],
      e.record,
      e.recordLabel,
      e.result,
      e.details,
      ...(request.includeIpAddress ? [e.ipAddress] : []),
    ]),
  )
  return { count: events.length }
}
