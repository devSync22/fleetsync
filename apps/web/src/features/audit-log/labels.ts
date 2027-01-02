import type { AuditCategory, AuditPeriod } from './types'

/** "Today, 19 Oct" style label for the period filter. */
export function periodOptions(now = new Date()): { id: AuditPeriod; label: string }[] {
  const today = now.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
  return [
    { id: 'today', label: `Today, ${today}` },
    { id: '24h', label: 'Last 24 hours' },
    { id: '7d', label: 'Last 7 days' },
    { id: '30d', label: 'Last 30 days' },
  ]
}

/** Short names for the Module filter and the row chips. */
export const categoryLabels: Record<AuditCategory, string> = {
  'sign-in': 'Sign-in',
  applications: 'Applications',
  accounts: 'Accounts',
  'profile-changes': 'Profile changes',
  other: 'Other',
}

/** The categories the API can filter by ("other" can't be filtered). */
export const filterableCategories: Exclude<AuditCategory, 'other'>[] = ['sign-in', 'applications', 'accounts', 'profile-changes']

/** Longer names for the details panel. */
export const categoryLongNames: Record<AuditCategory, string> = {
  'sign-in': 'Sign-in and security',
  applications: 'Account applications',
  accounts: 'User accounts',
  'profile-changes': 'Profile change requests',
  other: 'Other',
}
