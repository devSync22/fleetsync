import { PAGE_SIZE } from '@/lib/paging'
import { formatDate, formatDateTime } from '@/lib/utils'
import { apiClient } from '@/services/apiClient'
import { roleInfo, roleOrder } from '../roles'
import type { ActivityItem, Paged, UserAccount, UserRole, UsersQuery } from '../types'

/*
 * User accounts, from the Auth module:
 *   GET /auth/users?search&role&isActive&page&pageSize   accounts by name (admin and read-only owner)
 *   GET /auth/users/{id}                                 one account
 *   PUT /auth/users/{id}/status   { isActive }           admin only; deactivating ends all sessions
 *   GET /auth/audit-log?userId&pageSize                  the profile's "Recent activity"
 * The screens the API can't serve yet run on adminUsersMockApi.ts and are hidden.
 */

const API_PAGE_SIZE = 100

// ---- API shapes -----------------------------------------------------------------

export type ApiUser = {
  id: string
  fullName: string
  email: string
  phoneNumber: string | null
  role: UserRole | null
  isActive: boolean
  createdAt: string
  lastSignInAt: string | null
}

type ApiPaged<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

type ApiAuditEntry = { id: string; occurredAt: string; action: string; succeeded: boolean; userId: string | null; userFullName: string | null }

// ---- Mapping --------------------------------------------------------------------

/** "Today, 08:12" for today, otherwise "21 Sep 2026, 08:12"; "Never" before the first sign-in. */
function signInLabel(iso: string | null): string {
  if (!iso) return 'Never'
  const date = new Date(iso)
  return date.toDateString() === new Date().toDateString()
    ? `Today, ${date.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`
    : formatDateTime(date)
}

export function toUserAccount(u: ApiUser): UserAccount {
  // Every account has exactly one role (the API enforces it); "customer" only covers bad data.
  const role = u.role ?? 'customer'
  return {
    userId: u.id,
    name: u.fullName,
    email: u.email,
    role,
    status: u.isActive ? 'active' : 'deactivated',
    lastSignIn: signInLabel(u.lastSignInAt),
    isCompany: role === 'customer',
    // Not in the API yet: employee numbers, address, driver licence and trip summary.
    employeeId: null,
    phone: u.phoneNumber ?? '—',
    address: '',
    joined: u.createdAt,
    driver: null,
    monthSummary: null,
    recentActivity: [],
  }
}

/** "ACCOUNT_DEACTIVATED" → "Account deactivated". */
const humanize = (action: string) => {
  const words = action.toLowerCase().replaceAll('_', ' ')
  return words.charAt(0).toUpperCase() + words.slice(1)
}

/** One audit event as a "Recent activity" line. Events done by an admin to this account say who. */
function toActivity(e: ApiAuditEntry, userId: string): ActivityItem {
  const byOther = e.userId !== userId && e.userFullName ? ` · by ${e.userFullName}` : ''
  return {
    text: `${humanize(e.action)}${byOther}`,
    time: formatDateTime(new Date(e.occurredAt)),
    tone: !e.succeeded ? 'pending' : e.action === 'LOGIN' || e.action === 'LOGOUT' ? 'neutral' : 'success',
  }
}

const statusParam = (status: UsersQuery['status']) => (status === 'all' ? undefined : status === 'active')

// ---- Calls ----------------------------------------------------------------------

export async function getUsers(query: UsersQuery): Promise<Paged<UserAccount>> {
  const { data } = await apiClient.get<ApiPaged<ApiUser>>('/auth/users', {
    params: {
      search: query.search.trim() || undefined,
      role: query.role === 'all' ? undefined : query.role,
      isActive: statusParam(query.status),
      page: query.page,
      pageSize: PAGE_SIZE,
    },
  })
  return {
    items: data.items.map(toUserAccount),
    total: data.totalCount,
    page: data.page,
    pageSize: data.pageSize,
    pageCount: Math.max(1, Math.ceil(data.totalCount / data.pageSize)),
  }
}

/** One account plus its last 8 audit events for "Recent activity". */
export async function getUser(userId: string): Promise<UserAccount> {
  const id = encodeURIComponent(userId)
  const [{ data: user }, { data: activity }] = await Promise.all([
    apiClient.get<ApiUser>(`/auth/users/${id}`),
    apiClient.get<ApiPaged<ApiAuditEntry>>('/auth/audit-log', { params: { userId, page: 1, pageSize: 8 } }),
  ])
  return { ...toUserAccount(user), recentActivity: activity.items.map((e) => toActivity(e, userId)) }
}

/** Activates or deactivates an account. The API refuses an admin deactivating themselves. */
export async function setUserActive(userId: string, isActive: boolean): Promise<UserAccount> {
  await apiClient.put(`/auth/users/${encodeURIComponent(userId)}/status`, { isActive })
  // The status response has no role, so read the account back for the list and the sheet.
  const { data } = await apiClient.get<ApiUser>(`/auth/users/${encodeURIComponent(userId)}`)
  return toUserAccount(data)
}

/** Active accounts per role, for the Fleet Owner's User profiles tiles (one small request per role). */
export async function getRoleCounts(): Promise<Record<UserRole, number>> {
  const counts = await Promise.all(
    roleOrder.map(async (role) => {
      const { data } = await apiClient.get<ApiPaged<ApiUser>>('/auth/users', { params: { role, isActive: true, page: 1, pageSize: 1 } })
      return [role, data.totalCount] as const
    }),
  )
  return Object.fromEntries(counts) as Record<UserRole, number>
}

export type ExportTable = { fileName: string; header: string[]; rows: (string | number | null)[][] }

/** Every account (100 per request) as rows for the Export button. */
export async function getUsersExport(): Promise<ExportTable> {
  const users: UserAccount[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiPaged<ApiUser>>('/auth/users', { params: { page, pageSize: API_PAGE_SIZE } })
    users.push(...data.items.map(toUserAccount))
    if (data.items.length === 0 || page * API_PAGE_SIZE >= data.totalCount) break
  }
  return {
    fileName: `user-accounts-${new Date().toISOString().slice(0, 10)}.csv`,
    header: ['User ID', 'Name', 'Email', 'Phone', 'Role', 'Status', 'Joined', 'Last sign-in'],
    rows: users.map((u) => [u.userId, u.name, u.email, u.phone, roleInfo[u.role].label, u.status, formatDate(u.joined), u.lastSignIn]),
  }
}
