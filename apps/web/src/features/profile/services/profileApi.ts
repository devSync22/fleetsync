import { roleLabels } from '@/lib/accountLabels'
import { dayTime, longDate, longDateTime } from '@/lib/localTime'
import { initialsOf } from '@/lib/utils'
import { ApiError, apiClient } from '@/services/apiClient'
import type { AuthSession } from '@/services/sessionApi'
import { fieldLabels } from '../profileFields'
import type { ChangeRequest, ProfileDetails, ProfileField, ProfileOverview, SignInEvent } from '../types'

/*
 * The signed-in user's own profile, for every role with a Profile & settings page (the API takes the user from the
 * session, so no role or id is sent):
 *   GET  /auth/profile                           details, member since, last sign-in, last 5 sign-in / password events
 *   GET  /auth/profile-change-requests/mine      the user's change requests, newest first
 *   POST /auth/profile-change-requests           { field, newValue }: one request per changed detail
 *   POST /auth/change-password                   { currentPassword, newPassword } → a new session for this device
 * Detail changes are never applied directly: a Fleet Administrator approves each request
 * (for an administrator's own profile, another administrator).
 */

// ---- API shapes ----------------------------------------------------------------------------------------------

type ApiSecurityEvent = {
  id: string
  occurredAt: string
  /** LOGIN, LOGIN_FAILED, PASSWORD_CHANGED or PASSWORD_RESET. */
  action: string
  details: string | null
  ipAddress: string | null
}

type ApiProfile = {
  id: string
  fullName: string
  email: string
  phone: string | null
  role: string | null
  memberSince: string
  lastSignInAt: string | null
  passwordChangedAt: string | null
  recentSecurityEvents: ApiSecurityEvent[]
}

/** The profile fields as the API names them (the driver-only licence fields never appear on these pages). */
type ApiProfileField = 'full-name' | 'email' | 'phone'

type ApiProfileChange = {
  id: string
  field: string
  newValue: string
  status: 'pending' | 'approved' | 'rejected'
  requestedAt: string
  reviewedAt: string | null
  rejectionReason: string | null
}

// ---- Mapping -------------------------------------------------------------------------------------------------

const apiFieldOf: Record<ProfileField, ApiProfileField> = {
  fullName: 'full-name',
  workEmail: 'email',
  mobile: 'phone',
}

const fieldFromApi: Record<string, ProfileField | undefined> = {
  'full-name': 'fullName',
  email: 'workEmail',
  phone: 'mobile',
}

/** One audit event as the "Recent sign-in activity" card shows it. */
function toSignInEvent(event: ApiSecurityEvent): SignInEvent {
  const when = dayTime(event.occurredAt)
  switch (event.action) {
    case 'LOGIN':
      return { id: event.id, when, description: 'Signed in', outcome: 'success' }
    case 'LOGIN_FAILED':
      // The API notes why ("Wrong password", "Account deactivated"); keep its wording when it gives one.
      return { id: event.id, when, description: event.details ?? 'Sign-in failed', outcome: 'wrong-password' }
    case 'PASSWORD_RESET':
      return { id: event.id, when, description: 'Password reset by email link', outcome: 'password-changed' }
    default:
      return { id: event.id, when, description: 'Password changed', outcome: 'password-changed' }
  }
}

/** "Sent 8 Oct 2026", "Approved 9 Oct 2026" or "Rejected 9 Oct 2026: reason". */
function noteOf(change: ApiProfileChange): string {
  if (change.status === 'pending' || !change.reviewedAt) return `Sent ${longDate(change.requestedAt)}`
  if (change.status === 'approved') return `Approved ${longDate(change.reviewedAt)}`
  const reason = change.rejectionReason ? `: ${change.rejectionReason}` : ''
  return `Rejected ${longDate(change.reviewedAt)}${reason}`
}

/** Requests for fields these pages don't show (e.g. a driver's licence) are left out. */
function toChangeRequests(changes: ApiProfileChange[]): ChangeRequest[] {
  return changes.flatMap((change) => {
    const field = fieldFromApi[change.field]
    if (!field) return []
    return [
      {
        id: change.id,
        field,
        newValue: change.newValue,
        status: change.status === 'pending' ? 'pending-review' : change.status,
        note: noteOf(change),
      },
    ]
  })
}

function toOverview(profile: ApiProfile, changes: ApiProfileChange[]): ProfileOverview {
  return {
    profile: {
      initials: initialsOf(profile.fullName),
      roleLabel: (profile.role && roleLabels[profile.role]) ?? profile.role ?? '',
      memberSince: longDate(profile.memberSince),
      details: { fullName: profile.fullName, workEmail: profile.email, mobile: profile.phone ?? '' },
    },
    changeRequests: toChangeRequests(changes),
    security: {
      passwordLastChanged: profile.passwordChangedAt ? longDateTime(profile.passwordChangedAt) : 'never',
      lastSignIn: profile.lastSignInAt ? dayTime(profile.lastSignInAt) : 'never',
      signIns: profile.recentSecurityEvents.map(toSignInEvent),
    },
  }
}

// ---- Calls ---------------------------------------------------------------------------------------------------

/** The profile, its change requests and the security summary, fetched together for one page load. */
export async function getProfileOverview(): Promise<ProfileOverview> {
  const [profile, changes] = await Promise.all([
    apiClient.get<ApiProfile>('/auth/profile'),
    apiClient.get<ApiProfileChange[]>('/auth/profile-change-requests/mine'),
  ])
  return toOverview(profile.data, changes.data)
}

/**
 * Sends one change request per changed detail, one after another. If one is refused (for example the email is
 * already in use), the ones before it have still been sent, so the error says so; the page reloads the list either way.
 */
export async function submitChangeRequests(changes: Partial<ProfileDetails>): Promise<void> {
  const fields = Object.keys(changes) as ProfileField[]
  if (fields.length === 0) throw new ApiError('Change at least one detail first.', 400)

  let sent = 0
  for (const field of fields) {
    try {
      await apiClient.post('/auth/profile-change-requests', { field: apiFieldOf[field], newValue: changes[field] })
      sent++
    } catch (error) {
      if (!(error instanceof ApiError)) throw error
      // Validation puts the useful text on the value ("Enter a Sri Lankan mobile number"); name the detail it is about.
      const reason = `${fieldLabels[field]}: ${error.fieldError('newValue') ?? error.message}`
      const message = sent === 0 ? reason : `${sent} of ${fields.length} changes were sent. ${reason}`
      throw new ApiError(message, error.status, { errorCode: error.errorCode })
    }
  }
}

/**
 * Changes the password. The API signs out every other device and returns a new session for this one
 * (its refresh token comes back as the HttpOnly cookie); the caller passes the session to AuthContext.
 */
export async function changePassword(currentPassword: string, newPassword: string): Promise<AuthSession> {
  const { data } = await apiClient.post<AuthSession>('/auth/change-password', { currentPassword, newPassword })
  return data
}
