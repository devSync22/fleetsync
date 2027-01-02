/*
 * Labels for the Auth module's audit actions and role names, shared by the audit log and the admin dashboard
 * (moved out of features/audit-log once a second feature needed them).
 */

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
  STAFF_ACCOUNT_CREATED: 'Created a staff account',
  ROLE_CHANGED: 'Changed a user role',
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
