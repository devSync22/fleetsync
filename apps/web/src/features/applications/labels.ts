import type { ApplicantType, ApplicationTab, LicenceClass, RequestedRole } from './types'

/** Role names as the Applications frames write them. */
export const requestedRoleLabels: Record<RequestedRole, string> = {
  customer: 'Customer',
  driver: 'Driver',
  mechanic: 'Mechanic',
  coordinator: 'Operational Coordinator',
  owner: 'Fleet Owner',
}

/** Sri Lankan licence groups, named as the API sends them. */
export const licenceClassLabels: Record<LicenceClass, string> = {
  light: 'Light vehicle',
  'light-lorry': 'Light lorry',
  heavy: 'Heavy vehicle',
  'heavy-trailer': 'Heavy vehicle with trailer',
}

export const applicantTypeLabels: Record<ApplicantType, string> = { staff: 'Staff', company: 'Company' }

export const applicationTabs: { id: ApplicationTab; label: string }[] = [
  { id: 'open', label: 'Open' },
  { id: 'approved', label: 'Approved' },
  { id: 'rejected', label: 'Rejected' },
  { id: 'all', label: 'All' },
]

export const isApplicationTab = (value: string): value is ApplicationTab => applicationTabs.some((t) => t.id === value)
