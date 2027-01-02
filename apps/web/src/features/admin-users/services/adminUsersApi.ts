import { isLicenceClass, licenceClassLabels } from '@/lib/licenceClasses'
import { PAGE_SIZE } from '@/lib/paging'
import { formatDate, formatDateTime } from '@/lib/utils'
import { apiClient } from '@/services/apiClient'
import { permissions } from '../permissions'
import { roleInfo, roleOrder } from '../roles'
import type {
  ActivityItem,
  CompaniesQuery,
  CreatedUser,
  CreateUserInput,
  CustomerCompany,
  DriverAvailability,
  DriverRow,
  DriversQuery,
  LicenceStatus,
  Paged,
  StaffRole,
  UserAccount,
  UserRole,
  UsersQuery,
  UserTabCounts,
} from '../types'

/*
 * User accounts, from the Auth module:
 *   GET  /auth/users?search&role&isActive&page&pageSize        accounts by name (admin and read-only owner)
 *   GET  /auth/users/{id}                                      one account
 *   PUT  /auth/users/{id}/status   { isActive }                admin only; deactivating ends all sessions
 *   GET  /auth/audit-log?userId&pageSize                       the profile's "Recent activity"
 * Added in KAN-233 (admin only unless noted):
 *   POST /auth/users                                           create a staff account (setup link emailed)
 *   PUT  /auth/users/{id}/role     { role, reason, licence… }  change a staff role
 *   POST /auth/users/{id}/password-reset                       email a reset link
 *   GET  /auth/drivers?search&licenceClass&licenceStatus&isActive&page   drivers with licences (also owner)
 *   GET  /auth/customer-companies?search&status&page           companies with contacts (also owner)
 *   PUT  /auth/customer-companies/{id}/status   { isActive }   deactivate / reactivate every contact
 * Trip, order and payment figures (trips this month, outstanding balances) live in other modules and show "–".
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

// ---- Change role, password reset, create user (KAN-233) ----------------------------------

/** What Change role sends; moving someone to driver needs their licence. */
export type ChangeRoleInput = {
  role: Exclude<StaffRole, 'fleet-administrator'>
  reason: string
  driver: { licenceNumber: string; licenceClass: string; licenceExpiry: string } | null
}

/** Moves a staff member to another staff role. The API ends their sessions so the next sign-in has the new role. */
export async function changeUserRole(userId: string, input: ChangeRoleInput): Promise<UserAccount> {
  const { data } = await apiClient.put<ApiUser>(`/auth/users/${encodeURIComponent(userId)}/role`, {
    role: input.role,
    reason: input.reason.trim(),
    licenceNumber: input.driver?.licenceNumber.trim() || undefined,
    licenceClass: input.driver?.licenceClass || undefined,
    licenceExpiry: input.driver?.licenceExpiry || undefined,
  })
  return toUserAccount(data)
}

/** Emails the account a password reset link; answers with the address it went to. */
export async function sendPasswordReset(userId: string): Promise<{ email: string }> {
  const { data } = await apiClient.post<{ email: string }>(`/auth/users/${encodeURIComponent(userId)}/password-reset`)
  return data
}

/**
 * Creates a staff account. The API answers with the approved application holding the setup link: the account
 * itself appears in the list once the person opens the link and chooses a password.
 */
export async function createUser(input: CreateUserInput): Promise<CreatedUser> {
  const { data } = await apiClient.post<CreatedUser & { applicationId: string }>('/auth/users', {
    fullName: input.fullName.trim(),
    nic: input.nic.trim(),
    email: input.email.trim(),
    mobile: input.mobile.trim(),
    role: input.role,
    licenceNumber: input.driver?.licenceNumber.trim() || undefined,
    licenceClass: input.driver?.licenceClass || undefined,
    licenceExpiry: input.driver?.licenceExpiry || undefined,
  })
  return { applicationId: data.applicationId, reference: data.reference, email: data.email, activationLinkExpiresAt: data.activationLinkExpiresAt }
}

// ---- Drivers tab ----------------------------------------------------------------------

type ApiDriver = {
  userId: string
  fullName: string
  email: string
  phoneNumber: string | null
  isActive: boolean
  licenceNumber: string
  licenceClass: string
  licenceExpiry: string | null
  licenceStatus: LicenceStatus
  expiresInDays: number | null
}

type ApiDriverList = ApiPaged<ApiDriver> & { attention: ApiDriver[] }

/** Deactivated = off duty; an expired or missing licence blocks assignment; otherwise available. */
function availabilityOf(d: ApiDriver): DriverAvailability {
  if (!d.isActive) return 'off-duty'
  return d.licenceStatus === 'expired' || d.licenceStatus === 'missing' ? 'blocked' : 'available'
}

function toDriverRow(d: ApiDriver): DriverRow {
  return {
    userId: d.userId,
    name: d.fullName,
    phone: d.phoneNumber ?? '—',
    licenceNumber: d.licenceNumber,
    licenceClass: isLicenceClass(d.licenceClass) ? licenceClassLabels[d.licenceClass] : d.licenceClass,
    licenceExpiry: d.licenceExpiry ? formatDate(d.licenceExpiry) : 'Not recorded',
    licenceStatus: d.licenceStatus,
    expiresInDays: d.expiresInDays,
    availability: availabilityOf(d),
    // Trips module figures, not in the driver list yet.
    tripsThisMonth: null,
    kmThisMonth: null,
  }
}

const accountParam = (status: DriversQuery['account']) => (status === 'all' ? undefined : status === 'active')

export async function getDrivers(query: DriversQuery): Promise<Paged<DriverRow> & { attention: DriverRow[] }> {
  const { data } = await apiClient.get<ApiDriverList>('/auth/drivers', {
    params: {
      search: query.search.trim() || undefined,
      licenceClass: query.licenceClass === 'all' ? undefined : query.licenceClass,
      licenceStatus: query.licence === 'all' ? undefined : query.licence,
      isActive: accountParam(query.account),
      page: query.page,
      pageSize: PAGE_SIZE,
    },
  })
  return {
    items: data.items.map(toDriverRow),
    total: data.totalCount,
    page: data.page,
    pageSize: data.pageSize,
    pageCount: Math.max(1, Math.ceil(data.totalCount / data.pageSize)),
    attention: data.attention.map(toDriverRow),
  }
}

// ---- Customer companies tab --------------------------------------------------------------

type ApiCompany = {
  id: string
  companyName: string
  businessRegistrationNo: string
  billingAddress: string
  status: 'active' | 'inactive'
  contactCount: number
  activeContactCount: number
  primaryContact: { userId: string; fullName: string; email: string; phoneNumber: string | null } | null
}

function toCompany(c: ApiCompany): CustomerCompany {
  return {
    companyId: c.id,
    name: c.companyName,
    brNumber: c.businessRegistrationNo,
    contactName: c.primaryContact?.fullName ?? '—',
    contactEmail: c.primaryContact?.email ?? '',
    // Orders and Payments module figures, not in this list yet.
    ordersThisMonth: null,
    ordersNote: '',
    outstanding: null,
    balanceFlag: null,
    status: c.status,
    applicationId: null,
    billingAddress: c.billingAddress,
    phone: c.primaryContact?.phoneNumber ?? '—',
  }
}

export async function getCompanies(query: CompaniesQuery): Promise<Paged<CustomerCompany> & { overdue: CustomerCompany[] }> {
  const { data } = await apiClient.get<ApiPaged<ApiCompany>>('/auth/customer-companies', {
    params: {
      search: query.search.trim() || undefined,
      status: query.status === 'all' ? undefined : query.status,
      page: query.page,
      pageSize: PAGE_SIZE,
    },
  })
  return {
    items: data.items.map(toCompany),
    total: data.totalCount,
    page: data.page,
    pageSize: data.pageSize,
    pageCount: Math.max(1, Math.ceil(data.totalCount / data.pageSize)),
    // Overdue balances need the Payments module; none are flagged yet.
    overdue: [],
  }
}

/** Deactivates or reactivates every contact of a company at once. */
export async function setCompanyActive(companyId: string, isActive: boolean): Promise<CustomerCompany> {
  const { data } = await apiClient.put<ApiCompany>(`/auth/customer-companies/${encodeURIComponent(companyId)}/status`, { isActive })
  return toCompany(data)
}

// ---- Tab counts and export -----------------------------------------------------------------

/** Totals for the four tab pills (one small request each; only the counts are read). */
export async function getUserTabCounts(): Promise<UserTabCounts> {
  const [users, drivers, companies] = await Promise.all([
    apiClient.get<ApiPaged<ApiUser>>('/auth/users', { params: { page: 1, pageSize: 1 } }),
    apiClient.get<ApiDriverList>('/auth/drivers', { params: { page: 1, pageSize: 1 } }),
    apiClient.get<ApiPaged<ApiCompany>>('/auth/customer-companies', { params: { page: 1, pageSize: 1 } }),
  ])
  return {
    all: users.data.totalCount,
    drivers: drivers.data.totalCount,
    companies: companies.data.totalCount,
    roles: Object.keys(roleInfo).length,
  }
}

/** Every page of a list endpoint (100 per request), for the Export button. */
async function fetchAll<T>(url: string): Promise<T[]> {
  const items: T[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiPaged<T>>(url, { params: { page, pageSize: API_PAGE_SIZE } })
    items.push(...data.items)
    if (data.items.length === 0 || page * API_PAGE_SIZE >= data.totalCount) break
  }
  return items
}

/** Rows for the Export button of a tab, built from the full (unpaged) list. */
export async function getExport(tab: 'all' | 'drivers' | 'companies' | 'roles'): Promise<ExportTable> {
  const today = new Date().toISOString().slice(0, 10)
  if (tab === 'drivers') {
    const drivers = (await fetchAll<ApiDriver>('/auth/drivers')).map(toDriverRow)
    return {
      fileName: `drivers-${today}.csv`,
      header: ['Driver', 'Phone', 'Licence number', 'Licence class', 'Licence expiry', 'Licence status', 'Status'],
      rows: drivers.map((d) => [d.name, d.phone, d.licenceNumber, d.licenceClass, d.licenceExpiry, d.licenceStatus, d.availability]),
    }
  }
  if (tab === 'companies') {
    const companies = (await fetchAll<ApiCompany>('/auth/customer-companies')).map(toCompany)
    return {
      fileName: `customer-companies-${today}.csv`,
      header: ['Company', 'BR number', 'Contact', 'Email', 'Phone', 'Billing address', 'Status'],
      rows: companies.map((c) => [c.name, c.brNumber, c.contactName, c.contactEmail, c.phone, c.billingAddress, c.status]),
    }
  }
  if (tab === 'roles') {
    return {
      fileName: `roles-and-permissions-${today}.csv`,
      header: ['Module', ...roleOrder.map((role) => roleInfo[role].label)],
      rows: permissions.map((m) => [m.module, ...roleOrder.map((role) => m.access[role])]),
    }
  }
  return getUsersExport()
}

/** The Roles & permissions matrix: fixed product rules (see permissions.ts), served async like the other tabs. */
export async function getPermissions() {
  return permissions
}
