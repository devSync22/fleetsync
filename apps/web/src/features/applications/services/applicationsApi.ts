import { paginate, textMatches } from '@/lib/paging'
import { formatDateTime } from '@/lib/utils'
import { apiClient } from '@/services/apiClient'
import type {
  ApplicationDetail,
  ApplicationsPage,
  ApplicationsQuery,
  ApplicationStatus,
  ApplicationSummary,
  ApplicationTab,
  LicenceClass,
  RequestedRole,
  TimelineEntry,
} from '../types'

/*
 * Applications, from the Auth module (Fleet Administrator only):
 *   GET  /auth/applications?status&role&page&pageSize   list, newest first
 *   GET  /auth/applications/{id}                        details with the document list
 *   GET  /auth/applications/{id}/documents/{documentId} download one document
 *   POST /auth/applications/{id}/approve                 no body
 *   POST /auth/applications/{id}/reject                  { reason }
 *
 * The API filters by status and role only and returns no tab counts or text search, so the list
 * loads every application (100 per request) and filters, counts and pages it here. That is fine
 * for the number of applications a fleet gets; move it to the server if the list grows large.
 */

// ---- API shapes (JSON as the Auth module sends it) ----------------------------

type ApiApplicationStatus = 'pending' | 'approved' | 'rejected' | 'activated'

type ApiPaged<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

export type ApiApplicationSummary = {
  id: string
  reference: string
  fullName: string
  email: string
  role: RequestedRole
  status: ApiApplicationStatus
  emailVerified: boolean
  submittedAt: string
}

export type ApiApplicationDetails = {
  id: string
  reference: string
  applicationFormCode: string | null
  role: RequestedRole
  fullName: string
  nic: string | null
  email: string
  emailVerified: boolean
  mobile: string
  licenceNumber: string | null
  licenceClass: LicenceClass | null
  licenceExpiry: string | null
  companyName: string | null
  businessRegistrationNo: string | null
  billingAddress: string | null
  status: ApiApplicationStatus
  submittedAt: string
  reviewedAt: string | null
  reviewedByName: string | null
  rejectionReason: string | null
  activatedAt: string | null
  userId: string | null
  documents: { id: string; fileName: string; contentType: string; sizeBytes: number }[]
}

/** The API's largest page size for this list. */
const API_PAGE_SIZE = 100

// ---- Mapping to what the screens show -------------------------------------------

/** "activated" is still an approved application: the screens show activation on the account. */
const statusFromApi = (status: ApiApplicationStatus): ApplicationStatus =>
  status === 'pending' ? 'pending-review' : status === 'rejected' ? 'rejected' : 'approved'

/** "Just now", "5 hours ago", "2 days ago". */
function relativeTime(iso: string, now = Date.now()): string {
  const minutes = Math.max(0, Math.round((now - new Date(iso).getTime()) / 60_000))
  if (minutes < 60) return minutes <= 1 ? 'Just now' : `${minutes} minutes ago`
  const hours = Math.round(minutes / 60)
  if (hours < 24) return hours === 1 ? '1 hour ago' : `${hours} hours ago`
  const days = Math.round(hours / 24)
  return days === 1 ? '1 day ago' : `${days} days ago`
}

/** "2 days" (or "Less than a day"), for "Oldest waiting". */
function waitingFor(iso: string, now = Date.now()): string {
  const days = Math.floor((now - new Date(iso).getTime()) / 86_400_000)
  return days < 1 ? 'Less than a day' : days === 1 ? '1 day' : `${days} days`
}

/** 1_258_291 → "1.2 MB", 880_000 → "859 KB". */
function fileSize(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
  return `${Math.max(1, Math.round(bytes / 1024))} KB`
}

/** "application/pdf" → "PDF", "image/jpeg" → "JPG" (the only types the API accepts). */
const fileKind = (contentType: string) => (contentType === 'application/pdf' ? 'PDF' : contentType === 'image/jpeg' ? 'JPG' : 'File')

function toSummary(a: ApiApplicationSummary | ApiApplicationDetails): ApplicationSummary {
  return {
    id: a.id,
    applicationId: a.reference,
    name: a.fullName,
    email: a.email,
    // Customers apply on behalf of a company; every other role is staff.
    type: a.role === 'customer' ? 'company' : 'staff',
    requestedRole: a.role,
    status: statusFromApi(a.status),
    activated: a.status === 'activated',
    emailVerified: a.emailVerified,
    submittedLabel: relativeTime(a.submittedAt),
    submittedAt: formatDateTime(new Date(a.submittedAt)),
    submittedIso: a.submittedAt,
  }
}

/** Newest event first, as the Timeline card lists it. */
function timelineOf(a: ApiApplicationDetails): TimelineEntry[] {
  const entries: TimelineEntry[] = []
  if (a.activatedAt) {
    entries.push({ text: 'Account activated by the applicant', time: formatDateTime(new Date(a.activatedAt)), tone: 'success' })
  }
  if (a.reviewedAt) {
    const by = a.reviewedByName ?? 'a Fleet Administrator'
    const time = formatDateTime(new Date(a.reviewedAt))
    if (a.status === 'rejected') {
      entries.push({ text: `Rejected by ${by}`, time, tone: 'danger' })
    } else {
      const outcome = a.role === 'customer' ? 'account created' : 'activation link emailed'
      entries.push({ text: `Approved by ${by} · ${outcome}`, time, tone: 'success' })
    }
  }
  entries.push({ text: 'Application submitted', time: formatDateTime(new Date(a.submittedAt)), tone: 'neutral' })
  return entries
}

/** Checks the reviewer can see at a glance, worked out from what the API returns. */
function checksOf(a: ApiApplicationDetails) {
  const checks = [{ label: 'Email address verified', passed: a.emailVerified }]
  // Staff attach their NIC copy (and licence for drivers); customers attach nothing.
  if (a.role !== 'customer') checks.push({ label: 'Documents attached', passed: a.documents.length > 0 })
  if (a.role === 'driver') checks.push({ label: 'Licence details provided', passed: !!a.licenceNumber && !!a.licenceClass })
  return checks
}

export function toDetail(a: ApiApplicationDetails): ApplicationDetail {
  return {
    ...toSummary(a),
    fullName: a.fullName,
    nic: a.nic,
    mobile: a.mobile,
    address: a.billingAddress,
    company: a.role === 'customer' ? { name: a.companyName ?? '—', brNumber: a.businessRegistrationNo ?? '—' } : null,
    licence:
      a.role === 'driver' ? { licenceNumber: a.licenceNumber, licenceClass: a.licenceClass, licenceExpiry: a.licenceExpiry } : null,
    documents: a.documents.map((d) => ({
      documentId: d.id,
      name: d.fileName,
      meta: `${fileKind(d.contentType)} · ${fileSize(d.sizeBytes)}`,
    })),
    checks: checksOf(a),
    timeline: timelineOf(a),
    decidedAt: a.reviewedAt ? formatDateTime(new Date(a.reviewedAt)) : null,
    decidedBy: a.reviewedByName,
    rejectReason: a.rejectionReason,
  }
}

// ---- Calls ----------------------------------------------------------------------

/** Every application, newest first (follows the API's pages). */
async function getAllApplications(): Promise<ApplicationSummary[]> {
  const rows: ApplicationSummary[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiPaged<ApiApplicationSummary>>('/auth/applications', {
      params: { page, pageSize: API_PAGE_SIZE },
    })
    rows.push(...data.items.map(toSummary))
    if (data.items.length === 0 || page * API_PAGE_SIZE >= data.totalCount) return rows
  }
}

const inTab = (tab: ApplicationTab, a: ApplicationSummary) =>
  tab === 'all' || (tab === 'open' ? a.status === 'pending-review' : a.status === tab)

/** Filters (tab, type, role, search on name / reference / email) applied to the full list. */
function filterApplications(all: ApplicationSummary[], query: Omit<ApplicationsQuery, 'page'>) {
  const rows = all.filter(
    (a) =>
      inTab(query.tab, a) &&
      (query.type === 'all' || a.type === query.type) &&
      (query.role === 'all' || a.requestedRole === query.role) &&
      (textMatches(a.name, query.search) || textMatches(a.applicationId, query.search) || textMatches(a.email, query.search)),
  )
  // The Open tab is a work queue, so it lists the oldest first; the other tabs list the newest first.
  return query.tab === 'open' ? rows.reverse() : rows
}

export async function getApplications(query: ApplicationsQuery): Promise<ApplicationsPage> {
  const all = await getAllApplications()
  const tabCounts = {
    open: all.filter((a) => inTab('open', a)).length,
    approved: all.filter((a) => inTab('approved', a)).length,
    rejected: all.filter((a) => inTab('rejected', a)).length,
    all: all.length,
  }
  // The API lists newest first, so the last pending one has waited longest.
  const oldestOpen = all.filter((a) => a.status === 'pending-review').at(-1)
  return {
    ...paginate(filterApplications(all, query), query.page),
    tabCounts,
    oldestWaiting: oldestOpen ? waitingFor(oldestOpen.submittedIso) : null,
  }
}

export async function getApplication(id: string): Promise<ApplicationDetail> {
  const { data } = await apiClient.get<ApiApplicationDetails>(`/auth/applications/${encodeURIComponent(id)}`)
  return toDetail(data)
}

/**
 * Approves. Customers' accounts are created at once (they sign in with the password they chose);
 * staff are emailed a link to set their password, and the account exists once they do.
 */
export async function approveApplication(id: string): Promise<ApplicationDetail> {
  const { data } = await apiClient.post<ApiApplicationDetails>(`/auth/applications/${encodeURIComponent(id)}/approve`)
  return toDetail(data)
}

/** Rejects. `reason` is emailed to the applicant as written (max 500 characters). */
export async function rejectApplication(id: string, reason: string): Promise<ApplicationDetail> {
  const { data } = await apiClient.post<ApiApplicationDetails>(`/auth/applications/${encodeURIComponent(id)}/reject`, { reason })
  return toDetail(data)
}

/**
 * Downloads one attached document. It goes through apiClient (not a plain link) because the
 * endpoint needs the administrator's access token.
 */
export async function downloadApplicationDocument(id: string, documentId: string, fileName: string): Promise<void> {
  const { data } = await apiClient.get<Blob>(
    `/auth/applications/${encodeURIComponent(id)}/documents/${encodeURIComponent(documentId)}`,
    { responseType: 'blob' },
  )
  const url = URL.createObjectURL(data)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  URL.revokeObjectURL(url)
}

/** Every application matching the filters (all pages), for the Export button. */
export async function getApplicationsForExport(query: Omit<ApplicationsQuery, 'page'>): Promise<ApplicationSummary[]> {
  return filterApplications(await getAllApplications(), query)
}
