import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, apiClient } from '@/services/apiClient'
import { changePassword, getProfileOverview, submitChangeRequests } from './profileApi'

/** GET /auth/profile for a coordinator who has signed in, failed once and never changed their password. */
const apiProfile = {
  id: 'u1',
  fullName: 'Nimal Fernando',
  email: 'nimal@fleetsync.lk',
  phone: '+94771234567',
  role: 'coordinator',
  memberSince: '2026-03-14T04:30:00Z',
  lastSignInAt: '2026-12-29T03:15:00Z',
  passwordChangedAt: null,
  recentSecurityEvents: [
    { id: 'e2', occurredAt: '2026-12-29T03:15:00Z', action: 'LOGIN', details: null, ipAddress: '10.0.0.4' },
    { id: 'e1', occurredAt: '2026-12-29T03:14:00Z', action: 'LOGIN_FAILED', details: 'Wrong password', ipAddress: '10.0.0.4' },
  ],
}

/** GET /auth/profile-change-requests/mine: one of each status, plus a driver field the page doesn't show. */
const apiChanges = [
  { id: 'c3', field: 'phone', newValue: '+94770000000', status: 'pending', requestedAt: '2026-12-28T05:00:00Z', reviewedAt: null, rejectionReason: null },
  { id: 'c2', field: 'email', newValue: 'n.f@fleetsync.lk', status: 'rejected', requestedAt: '2026-12-01T05:00:00Z', reviewedAt: '2026-12-02T05:00:00Z', rejectionReason: 'Use your work address' },
  { id: 'c1', field: 'full-name', newValue: 'Nimal Fernando', status: 'approved', requestedAt: '2026-11-01T05:00:00Z', reviewedAt: '2026-11-02T05:00:00Z', rejectionReason: null },
  { id: 'c0', field: 'licence-class', newValue: 'b', status: 'pending', requestedAt: '2026-11-01T05:00:00Z', reviewedAt: null, rejectionReason: null },
]

/** Answers the two GETs of a page load by URL. */
function stubProfileGets() {
  return vi.spyOn(apiClient, 'get').mockImplementation(async (url: string) => {
    if (url === '/auth/profile') return { data: apiProfile }
    if (url === '/auth/profile-change-requests/mine') return { data: apiChanges }
    throw new Error(`unexpected GET ${url}`)
  })
}

afterEach(() => vi.restoreAllMocks())

describe('getProfileOverview', () => {
  it('maps the profile, its change requests and the sign-in activity', async () => {
    stubProfileGets()

    const overview = await getProfileOverview()

    expect(overview.profile).toEqual({
      initials: 'NF',
      roleLabel: 'Coordinator',
      memberSince: '14 Mar 2026',
      details: { fullName: 'Nimal Fernando', workEmail: 'nimal@fleetsync.lk', mobile: '+94771234567' },
    })
    // The driver-only licence request is left out; statuses use the page's names.
    expect(overview.changeRequests.map((r) => [r.id, r.field, r.status, r.note])).toEqual([
      ['c3', 'mobile', 'pending-review', 'Sent 28 Dec 2026'],
      ['c2', 'workEmail', 'rejected', 'Rejected 2 Dec 2026: Use your work address'],
      ['c1', 'fullName', 'approved', 'Approved 2 Nov 2026'],
    ])
    expect(overview.security.passwordLastChanged).toBe('never')
    expect(overview.security.signIns.map((e) => [e.description, e.outcome])).toEqual([
      ['Signed in', 'success'],
      ['Wrong password', 'wrong-password'],
    ])
  })
})

describe('submitChangeRequests', () => {
  it('sends one request per changed detail with the API field names', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: {} })

    await submitChangeRequests({ workEmail: 'new@fleetsync.lk', mobile: '0771112223' })

    expect(post.mock.calls).toEqual([
      ['/auth/profile-change-requests', { field: 'email', newValue: 'new@fleetsync.lk' }],
      ['/auth/profile-change-requests', { field: 'phone', newValue: '0771112223' }],
    ])
  })

  it('names the detail and says how many were sent when a later one is refused', async () => {
    const refused = new ApiError('One or more validation errors occurred.', 400, {
      errorCode: 'validation_failed',
      errors: { newValue: ['Enter a Sri Lankan mobile number.'] },
    })
    vi.spyOn(apiClient, 'post').mockResolvedValueOnce({ data: {} }).mockRejectedValueOnce(refused)

    const error = await submitChangeRequests({ fullName: 'Nimal F', mobile: '123' }).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).message).toBe('1 of 2 changes were sent. Mobile: Enter a Sri Lankan mobile number.')
    expect((error as ApiError).errorCode).toBe('validation_failed')
  })

  it('refuses an empty change without calling the API', async () => {
    const post = vi.spyOn(apiClient, 'post')

    await expect(submitChangeRequests({})).rejects.toThrow('Change at least one detail first.')
    expect(post).not.toHaveBeenCalled()
  })
})

describe('changePassword', () => {
  it('posts both passwords and returns the new session', async () => {
    const session = { accessToken: 'new-token', user: { id: 'u1' } }
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: session })

    await expect(changePassword('Old2026Pass', 'New2026Pass')).resolves.toBe(session)
    expect(post).toHaveBeenCalledWith('/auth/change-password', { currentPassword: 'Old2026Pass', newPassword: 'New2026Pass' })
  })
})
