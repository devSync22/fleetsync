import { actionLabels, roleLabels } from '@/lib/accountLabels'
import { dayTime, localDay, timeOf } from '@/lib/localTime'
import { apiClient } from '@/services/apiClient'
import type { AdminDashboard, AuditEvent, PendingApplication, PendingChangeRequest, RoleCount } from '../types'

/*
 * Fleet Administrator dashboard, from the Auth module (KAN-233):
 *   GET /auth/admin-dashboard   account counts, the oldest pending applications and profile changes, recent audit events
 * Everything comes from accounts, applications, change requests and the audit log, so no other module is involved.
 */

// ---- API shapes -----------------------------------------------------------------

type ApiApplication = {
  id: string
  reference: string
  fullName: string
  email: string
  role: string
  submittedAt: string
}

type ApiChangeRequest = { id: string; userId: string; fullName: string; role: string | null; field: string; requestedAt: string }

type ApiAuditEntry = {
  id: string
  occurredAt: string
  action: string
  succeeded: boolean
  entityType: string
  entityId: string | null
  userFullName: string | null
  userRole: string | null
  subjectName: string | null
}

type ApiDashboard = {
  activeUsers: number
  deactivatedUsers: number
  usersByRole: { role: string; total: number; active: number }[]
  pendingApplicationCount: number
  oldestPendingApplicationAt: string | null
  pendingApplications: ApiApplication[]
  pendingChangeRequestCount: number
  pendingChangeRequests: ApiChangeRequest[]
  auditEventsToday: number
  lastAuditEventAt: string | null
  recentAudit: ApiAuditEntry[]
}

// ---- Labels ---------------------------------------------------------------------

/** "Users by role" card rows, in the frame's order (plural labels). */
const roleRows: { role: string; label: string }[] = [
  { role: 'customer', label: 'Customers' },
  { role: 'driver', label: 'Drivers' },
  { role: 'mechanic', label: 'Mechanics' },
  { role: 'coordinator', label: 'Coordinators' },
  { role: 'fleet-administrator', label: 'Administrators' },
  { role: 'owner', label: 'Fleet owners' },
]

/** What the profile change is about, as the "Change requests" card writes it. */
const fieldLabels: Record<string, string> = {
  'full-name': 'Full name',
  phone: 'Mobile number',
  email: 'Email address',
  'licence-number': 'Licence number',
  'licence-class': 'Licence class',
  'licence-expiry': 'Licence expiry date',
}

/** Product updates for the "What's new" ticker (not from the API: written with each release). */
const whatsNew = [
  'Create staff accounts and change roles from User accounts',
  'Manage vehicles: add, edit and retire them from Vehicles',
  'Export the audit log as CSV',
]

// ---- Mapping --------------------------------------------------------------------

/** "Today, 09:14", "Yesterday" or "3 days ago", as the applications card shows when something arrived. */
function submittedLabel(iso: string, now = new Date()): string {
  const days = Math.round((Date.parse(localDay(now)) - Date.parse(localDay(iso))) / 86_400_000)
  if (days <= 0) return dayTime(iso)
  if (days === 1) return 'Yesterday'
  return `${days} days ago`
}

/** "2 days" / "1 day" / "less than a day": how long the oldest application has waited. */
function waitLabel(iso: string | null, now = new Date()): string {
  if (!iso) return ''
  const days = Math.floor((now.getTime() - Date.parse(iso)) / 86_400_000)
  if (days < 1) return 'less than a day'
  return days === 1 ? '1 day' : `${days} days`
}

function toApplication(a: ApiApplication): PendingApplication {
  return {
    // The review page is addressed by the application's id.
    applicationId: a.id,
    name: a.fullName,
    email: a.email,
    type: a.role === 'customer' ? 'Company' : 'Staff',
    requestedRole: roleLabels[a.role] ?? a.role,
    submittedLabel: submittedLabel(a.submittedAt),
  }
}

function toChangeRequest(r: ApiChangeRequest): PendingChangeRequest {
  return {
    requestId: r.id,
    who: r.role ? `${r.fullName} · ${roleLabels[r.role] ?? r.role}` : r.fullName,
    field: fieldLabels[r.field] ?? r.field,
  }
}

function toAuditEvent(e: ApiAuditEntry): AuditEvent {
  return {
    eventId: e.id,
    time: timeOf(e.occurredAt),
    userName: e.userFullName ?? 'System',
    userRole: e.userRole ? (roleLabels[e.userRole] ?? e.userRole) : 'Not signed in',
    action: actionLabels[e.action] ?? e.action,
    // Events about an account name the person; others show the record id.
    record: e.subjectName ?? e.entityId ?? e.entityType,
    result: e.succeeded ? 'success' : 'failed',
  }
}

export function toAdminDashboard(d: ApiDashboard): AdminDashboard {
  const counts = new Map(d.usersByRole.map((r) => [r.role, r.active]))
  const usersByRole: RoleCount[] = roleRows.map((r) => ({ label: r.label, count: counts.get(r.role) ?? 0 }))

  return {
    activeUsers: d.activeUsers,
    deactivatedUsers: d.deactivatedUsers,
    pendingApplications: d.pendingApplications.map(toApplication),
    pendingApplicationCount: d.pendingApplicationCount,
    oldestApplicationWait: waitLabel(d.oldestPendingApplicationAt),
    changeRequests: d.pendingChangeRequests.map(toChangeRequest),
    changeRequestCount: d.pendingChangeRequestCount,
    auditEventsToday: d.auditEventsToday,
    lastAuditEventAt: d.lastAuditEventAt ? timeOf(d.lastAuditEventAt) : '',
    usersByRole,
    recentAudit: d.recentAudit.map(toAuditEvent),
    whatsNew,
  }
}

export async function getAdminDashboard(): Promise<AdminDashboard> {
  const { data } = await apiClient.get<ApiDashboard>('/auth/admin-dashboard')
  return toAdminDashboard(data)
}
