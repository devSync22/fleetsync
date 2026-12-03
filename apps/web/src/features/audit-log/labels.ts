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

/** Readable text for each action the Auth module records; unknown codes fall back to the code itself. */
export const actionLabels: Record<string, string> = {
  LOGIN: 'Signed in',
  LOGIN_FAILED: 'Sign-in failed',
  LOCKED_OUT: 'Account locked after failed sign-ins',
  LOGOUT: 'Signed out',
  REFRESH_TOKEN_REUSE: 'Reused sign-in token, all sessions ended',
  PASSWORD_RESET_REQUESTED: 'Asked for a password reset',
  PASSWORD_RESET: 'Reset password',
  PASSWORD_CHANGED: 'Changed password',
  APPLICATION_SUBMITTED: 'Submitted an application',
  EMAIL_VERIFIED: 'Verified email address',
  APPLICATION_APPROVED: 'Approved an application',
  APPLICATION_REJECTED: 'Rejected an application',
  ACCOUNT_ACTIVATED: 'Activated account',
  ACCOUNT_DEACTIVATED: 'Deactivated an account',
  ACCOUNT_REACTIVATED: 'Reactivated an account',
  PROFILE_CHANGE_REQUESTED: 'Asked to change profile details',
  PROFILE_CHANGE_APPROVED: 'Approved a profile change',
  PROFILE_CHANGE_REJECTED: 'Rejected a profile change',
}

/** Role names as the screens write them. */
export const roleLabels: Record<string, string> = {
  owner: 'Fleet Owner',
  'fleet-administrator': 'Fleet Administrator',
  coordinator: 'Coordinator',
  driver: 'Driver',
  mechanic: 'Mechanic',
  customer: 'Customer',
}
