import type { LicenceClass } from '@/lib/licenceClasses'
import type { Paged } from '@/lib/paging'

/**
 * Review status as the screens show it. The API also has "activated" (a staff member who set
 * their password); the screens treat that as approved and show it on the account instead.
 */
export type ApplicationStatus = 'pending-review' | 'approved' | 'rejected'
/** Customers apply for a company account; everyone else applies as staff. */
export type ApplicantType = 'staff' | 'company'
/** Roles people can apply for (the API's ApplicantRole). Fleet Administrators are only ever assigned. */
export type RequestedRole = 'customer' | 'driver' | 'mechanic' | 'coordinator' | 'owner'
/** Sri Lankan licence groups, as the API names them. */
export type { LicenceClass }

/** One file the applicant attached. Downloaded through the API (it needs the admin's token). */
export type ApplicationDocument = {
  documentId: string
  name: string
  /** "PDF · 1.2 MB" */
  meta: string
}

/** Licence details the driver typed into the application form. */
export type LicenceDetails = {
  licenceNumber: string | null
  licenceClass: LicenceClass | null
  /** yyyy-MM-dd */
  licenceExpiry: string | null
}

export type AutomaticCheck = { label: string; passed: boolean }

export type TimelineEntry = { text: string; time: string; tone: 'accent' | 'success' | 'neutral' | 'danger' }

/** One row of the Applications list. */
export type ApplicationSummary = {
  /** The API id (a GUID): used in the review URL and for every call. */
  id: string
  /** The reference shown to people ("REG-2026-00012"). */
  applicationId: string
  name: string
  email: string
  type: ApplicantType
  requestedRole: RequestedRole
  status: ApplicationStatus
  /** Approved staff only: true once they have set their password and the account exists. */
  activated: boolean
  emailVerified: boolean
  /** "2 days ago" */
  submittedLabel: string
  /** "17 Oct 2026, 10:12" */
  submittedAt: string
  /** ISO timestamp, for sorting and "Oldest waiting". */
  submittedIso: string
}

/** Everything the Review page shows. */
export type ApplicationDetail = ApplicationSummary & {
  fullName: string
  nic: string | null
  mobile: string
  /** Customers: the company's billing address. */
  address: string | null
  /** Customer applicants only. */
  company: { name: string; brNumber: string } | null
  /** Driver applicants only. */
  licence: LicenceDetails | null
  documents: ApplicationDocument[]
  checks: AutomaticCheck[]
  timeline: TimelineEntry[]
  /** Approved / rejected: when and by whom ("17 Oct 2026, 10:12"). */
  decidedAt: string | null
  decidedBy: string | null
  /** Rejected: the reason emailed to the applicant. */
  rejectReason: string | null
}

export type ApplicationTab = 'open' | 'approved' | 'rejected' | 'all'

export type ApplicationsQuery = {
  tab: ApplicationTab
  search: string
  type: ApplicantType | 'all'
  role: RequestedRole | 'all'
  page: number
}

export type ApplicationsPage = Paged<ApplicationSummary> & {
  tabCounts: Record<ApplicationTab, number>
  /** "2 days", for "Oldest waiting: 2 days" on the Open tab. */
  oldestWaiting: string | null
}
