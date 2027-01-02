import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from '@/services/apiClient'
import { renderRoute } from '@/test/renderRoute'
import type { ApiProfileChange } from '../services/changeApprovalsApi'
import { ChangeApprovalsPage } from './ChangeApprovalsPage'

/** A pending phone change as GET /auth/profile-change-requests returns it. */
const phoneChange: ApiProfileChange = {
  id: 'c0ffee00-0000-4000-8000-000000000001',
  userId: 'u-1',
  userFullName: 'Kasun Perera',
  userEmail: 'kasun@example.lk',
  field: 'phone',
  oldValue: '0771234567',
  newValue: '0768823301',
  status: 'pending',
  requestedAt: '2026-12-01T03:30:00Z',
  reviewedAt: null,
  rejectionReason: null,
}

/** Stubs the list: the pending tab has `phoneChange`; counts come from totalCount. */
function stubList() {
  return vi.spyOn(apiClient, 'get').mockImplementation(async (_url, config) => {
    const { status, pageSize } = (config?.params ?? {}) as { status: string; pageSize: number }
    const items = status === 'pending' ? [phoneChange] : []
    return { data: { items: pageSize === 1 ? items.slice(0, 1) : items, page: 1, pageSize, totalCount: items.length } }
  })
}

afterEach(() => vi.restoreAllMocks())

describe('ChangeApprovalsPage', () => {
  it('lists pending changes from the API and approves one', async () => {
    const get = stubList()
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({
      data: { ...phoneChange, status: 'approved', reviewedAt: '2026-12-03T05:00:00Z' },
    })
    const user = renderRoute(<ChangeApprovalsPage />, { path: '/admin/change-approvals' })

    const card = await screen.findByRole('article', { name: 'Kasun Perera, Mobile number' })
    expect(within(card).getByText('0771234567')).toBeInTheDocument()
    expect(within(card).getByText('0768823301')).toBeInTheDocument()
    expect(get).toHaveBeenCalledWith('/auth/profile-change-requests', { params: { status: 'pending', page: 1, pageSize: 100 } })
    expect(screen.getByRole('tab', { name: /Pending/ })).toHaveTextContent('1')

    await user.click(within(card).getByRole('button', { name: 'Approve' }))

    expect(post).toHaveBeenCalledWith(`/auth/profile-change-requests/${phoneChange.id}/approve`)
    expect(await screen.findByText(/Kasun Perera’s profile was updated/)).toBeInTheDocument()
  })

  it('shows the API’s message when an admin reviews their own change', async () => {
    stubList()
    vi.spyOn(apiClient, 'post').mockRejectedValue(
      new ApiError('You can’t review a change to your own profile.', 403, { errorCode: 'profile_change.self_review' }),
    )
    const user = renderRoute(<ChangeApprovalsPage />, { path: '/admin/change-approvals' })

    const card = await screen.findByRole('article', { name: 'Kasun Perera, Mobile number' })
    await user.click(within(card).getByRole('button', { name: 'Approve' }))

    expect(await screen.findByText('You can’t review a change to your own profile.')).toBeInTheDocument()
  })

  it('rejects with a reason', async () => {
    stubList()
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({
      data: { ...phoneChange, status: 'rejected', reviewedAt: '2026-12-03T05:00:00Z', rejectionReason: 'Number not reachable.' },
    })
    const user = renderRoute(<ChangeApprovalsPage />, { path: '/admin/change-approvals' })

    const card = await screen.findByRole('article', { name: 'Kasun Perera, Mobile number' })
    await user.click(within(card).getByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('dialog')
    await user.type(within(dialog).getByLabelText(/Reason/), 'Number not reachable.')
    await user.click(within(dialog).getByRole('button', { name: 'Reject change' }))

    expect(post).toHaveBeenCalledWith(`/auth/profile-change-requests/${phoneChange.id}/reject`, { reason: 'Number not reachable.' })
    expect(await screen.findByText(/change was rejected/)).toBeInTheDocument()
  })
})
