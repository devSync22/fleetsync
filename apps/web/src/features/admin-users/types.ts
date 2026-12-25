import type { LicenceClass } from '@/lib/licenceClasses'
import type { Paged } from '@/lib/paging'

export type { Paged }

/** The six roles; values match the Auth module's role names (see docs/runbooks/auth-module.md). */
export type UserRole = 'customer' | 'driver' | 'mechanic' | 'coordinator' | 'fleet-administrator' | 'owner'

export type AccountStatus = 'active' | 'deactivated'

/** "missing": no expiry date recorded, so the driver can't be assigned until it is added. */
export type LicenceStatus = 'valid' | 'expiring' | 'expired' | 'missing'

export type DriverDetails = {
  licenceNumber: string
  /** "Heavy vehicle (C)" */
  licenceClass: string
  /** ISO date */
  licenceExpiry: string
  licenceStatus: LicenceStatus
}

export type ActivityItem = {
  text: string
  time: string
  /** Colour of the dot: success = completed, neutral = sign-in, pending = issue / warning. */
  tone: 'success' | 'neutral' | 'pending'
}

/** One row of "All users", plus what the View profile sheet shows. */
export type UserAccount = {
  userId: string
  name: string
  email: string
  role: UserRole
  status: AccountStatus
  /** "Today, 08:12", "Now", "21 Sep 2026" */
  lastSignIn: string
  /** Customer accounts are companies: grey square-ish avatar, no employee ID. */
  isCompany: boolean
  employeeId: string | null
  phone: string
  address: string
  /** ISO date */
  joined: string
  driver: DriverDetails | null
  /** "18 trips · 2,140 km" for drivers; null for roles without trips. */
  monthSummary: string | null
  recentActivity: ActivityItem[]
}

export type UsersQuery = { search: string; role: UserRole | 'all'; status: AccountStatus | 'all'; page: number }

/** Counts for the four tab pills. */
export type UserTabCounts = { all: number; drivers: number; companies: number; roles: number }

// ---- Drivers tab ------------------------------------------------------------

/** Driver availability as the Drivers tab shows it. Blocked = licence expired, cannot be assigned. */
export type DriverAvailability = 'on-trip' | 'available' | 'assigned' | 'off-duty' | 'blocked'

export type DriverRow = {
  userId: string
  name: string
  phone: string
  licenceNumber: string
  /** Short class shown in the list: "Heavy (C)", "Light (B)", "Heavy (CE)". */
  licenceClass: string
  licenceExpiry: string
  licenceStatus: LicenceStatus
  /** Days left, for "Expires in 14 days". */
  expiresInDays: number | null
  availability: DriverAvailability
  /** Trip figures live in the Trips module and aren't in the driver list yet: null shows "–". */
  tripsThisMonth: number | null
  kmThisMonth: number | null
}

/** Drivers tab filters, as the API can apply them (trip-based states like "on trip" live in the Trips module). */
export type DriversQuery = {
  search: string
  licenceClass: LicenceClass | 'all'
  licence: LicenceStatus | 'all'
  account: AccountStatus | 'all'
  page: number
}

// ---- Customer companies tab -------------------------------------------------

/** "active" while at least one contact can sign in; "inactive" when every contact is deactivated. */
export type CompanyStatus = 'active' | 'inactive'

export type CustomerCompany = {
  companyId: string
  name: string
  /** Business registration number, "PV 00012345". */
  brNumber: string
  contactName: string
  contactEmail: string
  /** Order and payment figures live in the Orders and Payments modules and aren't in this list yet: null shows "–". */
  ordersThisMonth: number | null
  /** Second line under the order count: "LKR 1.28M total", "New applicant". */
  ordersNote: string
  /** null = not applicable yet (new applicant). */
  outstanding: number | null
  /** Due-soon / overdue tag under the outstanding amount. */
  balanceFlag: { tone: 'pending' | 'danger'; label: string } | null
  status: CompanyStatus
  /** Set while the company's application is still waiting for review. */
  applicationId: string | null
  billingAddress: string
  phone: string
}

export type CompaniesQuery = { search: string; status: CompanyStatus | 'all'; page: number }

// ---- Roles & permissions tab ------------------------------------------------

export type Access = 'full' | 'own' | 'view' | 'assigned' | 'report' | 'none'

export type ModulePermissions = {
  module: string
  description: string
  access: Record<UserRole, Access>
}

// ---- Create user ------------------------------------------------------------

/** Staff roles an administrator can create directly (customers register themselves). */
export type StaffRole = Exclude<UserRole, 'customer'>

/** Roles an administrator can create; Fleet Administrators are set up by an operator (DI-02). */
export type CreatableRole = Exclude<StaffRole, 'fleet-administrator'>

/**
 * What the Create user form sends (POST /auth/users). The person is emailed a setup link and chooses their own
 * password, so the administrator never sets or sees one.
 */
export type CreateUserInput = {
  fullName: string
  nic: string
  email: string
  mobile: string
  role: CreatableRole
  driver: { licenceNumber: string; licenceClass: LicenceClass; licenceExpiry: string } | null
}

/** The approved application that holds the setup link; the account appears once the person activates it. */
export type CreatedUser = { applicationId: string; reference: string; email: string; activationLinkExpiresAt: string }
