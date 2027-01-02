import { formatDate, formatDateTime } from '@/lib/utils'
import { apiClient } from '@/services/apiClient'
import type { ChangeRequest, ChangeRequestsResult, ChangeRequestStatus } from '../types'

/*
 * Profile change requests, from the Auth module (Fleet Administrator only):
 *   GET  /auth/profile-change-requests?status&page&pageSize   review list, oldest first
 *   POST /auth/profile-change-requests/{id}/approve           applies the new value to the account
 *   POST /auth/profile-change-requests/{id}/reject            { reason }
 *
 * The API refuses an admin reviewing their own change (errorCode "profile_change.self_review");
 * its message is shown as-is. It has no proof documents, reasons or reviewer names yet, so the
 * cards leave those out.
 */

// ---- API shapes -----------------------------------------------------------------

type ApiProfileField = 'full-name' | 'phone' | 'email' | 'licence-number' | 'licence-class' | 'licence-expiry'

export type ApiProfileChange = {
  id: string
  userId: string
  userFullName: string
  userEmail: string
  field: ApiProfileField
  oldValue: string | null
  newValue: string
  status: ChangeRequestStatus
  requestedAt: string
  reviewedAt: string | null
  rejectionReason: string | null
}

type ApiPaged<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

const API_PAGE_SIZE = 100
const BASE = '/auth/profile-change-requests'

// ---- Mapping --------------------------------------------------------------------

/** How each field is labelled, and whether its values are codes/numbers (shown in mono). */
const fieldInfo: Record<ApiProfileField, { label: string; mono: boolean }> = {
  'full-name': { label: 'Full name', mono: false },
  phone: { label: 'Mobile number', mono: true },
  email: { label: 'Email', mono: false },
  'licence-number': { label: 'Licence number', mono: true },
  'licence-class': { label: 'Licence class', mono: false },
  'licence-expiry': { label: 'Licence expiry', mono: true },
}

/** Licence classes as the API stores them ("light-lorry") → readable names. */
const licenceClassNames: Record<string, string> = {
  light: 'Light vehicle',
  'light-lorry': 'Light lorry',
  heavy: 'Heavy vehicle',
  'heavy-trailer': 'Heavy vehicle with trailer',
}

/** Makes a stored value readable for its field (dates and licence classes); empty shows a dash. */
function displayValue(field: ApiProfileField, value: string | null): string {
  if (!value) return '—'
  if (field === 'licence-expiry') return formatDate(value)
  if (field === 'licence-class') return licenceClassNames[value] ?? value
  return value
}

export function toChangeRequest(c: ApiProfileChange): ChangeRequest {
  const info = fieldInfo[c.field]
  return {
    requestId: c.id,
    userId: c.userId,
    userName: c.userFullName,
    userEmail: c.userEmail,
    submittedAt: formatDateTime(new Date(c.requestedAt)),
    changes: [
      {
        field: info?.label ?? c.field,
        current: displayValue(c.field, c.oldValue),
        proposed: displayValue(c.field, c.newValue),
        mono: info?.mono,
      },
    ],
    status: c.status,
    decidedAt: c.reviewedAt ? formatDateTime(new Date(c.reviewedAt)) : null,
    rejectReason: c.rejectionReason,
  }
}

// ---- Calls ----------------------------------------------------------------------

/** How many requests have this status (one tiny page, read from totalCount). */
async function countWithStatus(status: ChangeRequestStatus): Promise<number> {
  const { data } = await apiClient.get<ApiPaged<ApiProfileChange>>(BASE, { params: { status, page: 1, pageSize: 1 } })
  return data.totalCount
}

/** Every request with this status, oldest first (follows the API's pages). */
async function getAllWithStatus(status: ChangeRequestStatus): Promise<ChangeRequest[]> {
  const rows: ChangeRequest[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiPaged<ApiProfileChange>>(BASE, { params: { status, page, pageSize: API_PAGE_SIZE } })
    rows.push(...data.items.map(toChangeRequest))
    if (data.items.length === 0 || page * API_PAGE_SIZE >= data.totalCount) return rows
  }
}

/** One tab's requests plus the counts for all three tabs. */
export async function getChangeRequests(status: ChangeRequestStatus): Promise<ChangeRequestsResult> {
  const [requests, pending, approved, rejected] = await Promise.all([
    getAllWithStatus(status),
    countWithStatus('pending'),
    countWithStatus('approved'),
    countWithStatus('rejected'),
  ])
  return { requests, counts: { pending, approved, rejected } }
}

/** Approves and applies the new value; the user is told by email. */
export async function approveChangeRequest(requestId: string): Promise<ChangeRequest> {
  const { data } = await apiClient.post<ApiProfileChange>(`${BASE}/${encodeURIComponent(requestId)}/approve`)
  return toChangeRequest(data)
}

/** Rejects with a reason the user is emailed. */
export async function rejectChangeRequest(requestId: string, reason: string): Promise<ChangeRequest> {
  const { data } = await apiClient.post<ApiProfileChange>(`${BASE}/${encodeURIComponent(requestId)}/reject`, { reason: reason.trim() })
  return toChangeRequest(data)
}
