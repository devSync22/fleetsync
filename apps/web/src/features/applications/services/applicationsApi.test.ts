import { afterEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { getApplications, type ApiApplicationSummary } from './applicationsApi'

/** One list row as GET /auth/applications returns it. */
function row(n: number, overrides: Partial<ApiApplicationSummary> = {}): ApiApplicationSummary {
  return {
    id: `id-${n}`,
    reference: `REG-2026-${String(n).padStart(5, '0')}`,
    fullName: `Applicant ${n}`,
    email: `applicant${n}@example.lk`,
    role: 'driver',
    status: 'pending',
    emailVerified: true,
    // Newest first, as the API sorts it.
    submittedAt: new Date(Date.UTC(2026, 10, 30 - n)).toISOString(),
    ...overrides,
  }
}

afterEach(() => vi.restoreAllMocks())

describe('getApplications', () => {
  it('maps API statuses onto the tabs and counts them', async () => {
    const rows = [
      row(1),
      row(2, { status: 'approved' }),
      row(3, { status: 'activated' }),
      row(4, { status: 'rejected' }),
      row(5, { role: 'customer' }),
    ]
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: rows, page: 1, pageSize: 100, totalCount: rows.length } })

    const page = await getApplications({ tab: 'approved', search: '', type: 'all', role: 'all', page: 1 })

    // "activated" is an approved application whose account now exists.
    expect(page.tabCounts).toEqual({ open: 2, approved: 2, rejected: 1, all: 5 })
    expect(page.items.map((a) => [a.applicationId, a.activated])).toEqual([
      ['REG-2026-00002', false],
      ['REG-2026-00003', true],
    ])
  })

  it('lists the Open tab oldest first and filters by type and search', async () => {
    const rows = [row(1), row(2, { role: 'customer', fullName: 'Lanka Tiles contact' }), row(3)]
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: rows, page: 1, pageSize: 100, totalCount: rows.length } })

    const open = await getApplications({ tab: 'open', search: '', type: 'staff', role: 'all', page: 1 })
    expect(open.items.map((a) => a.id)).toEqual(['id-3', 'id-1'])

    const search = await getApplications({ tab: 'all', search: 'lanka', type: 'all', role: 'all', page: 1 })
    expect(search.items.map((a) => [a.id, a.type])).toEqual([['id-2', 'company']])
  })

  it('follows the API pages until every application is loaded', async () => {
    const first = Array.from({ length: 100 }, (_, i) => row(i + 1))
    const get = vi
      .spyOn(apiClient, 'get')
      .mockResolvedValueOnce({ data: { items: first, page: 1, pageSize: 100, totalCount: 101 } })
      .mockResolvedValueOnce({ data: { items: [row(101)], page: 2, pageSize: 100, totalCount: 101 } })

    const page = await getApplications({ tab: 'all', search: '', type: 'all', role: 'all', page: 1 })

    expect(get).toHaveBeenCalledTimes(2)
    expect(get).toHaveBeenLastCalledWith('/auth/applications', { params: { page: 2, pageSize: 100 } })
    expect(page.total).toBe(101)
  })
})
