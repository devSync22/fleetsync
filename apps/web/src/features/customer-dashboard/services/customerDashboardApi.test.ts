import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from '@/services/apiClient'
import { getCustomerDashboard } from './customerDashboardApi'

vi.mock('@/services/apiClient', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/services/apiClient')>()),
  apiClient: { get: vi.fn() },
}))

const get = vi.mocked(apiClient.get)

beforeEach(() => {
  vi.clearAllMocks()
})

describe('getCustomerDashboard', () => {
  it('asks the API once and maps the answer', async () => {
    get.mockResolvedValue({
      data: {
        customer: { fullName: 'Dilini Perera', companyName: 'Lanka Tiles PLC' },
        kpis: { openOrders: 1, quotationsToReview: 0, tripsInProgress: 0, completedThisMonth: 0, completedThisMonthUnpaid: 0 },
        soonestQuotation: null,
        latestOrders: [],
        activeTrip: null,
        recentPayments: [],
      },
    })

    const dashboard = await getCustomerDashboard()

    expect(get).toHaveBeenCalledWith('/customer/dashboard')
    expect(dashboard).toMatchObject({ greetingName: 'Dilini', companyName: 'Lanka Tiles PLC', activeTrip: null })
    expect(dashboard.kpis.openOrders.value).toBe(1)
  })

  it('passes an API error on to the page', async () => {
    get.mockRejectedValue(new ApiError('You need a customer profile.', 403, { errorCode: 'orders.customer_profile_missing' }))

    await expect(getCustomerDashboard()).rejects.toMatchObject({ status: 403, errorCode: 'orders.customer_profile_missing' })
  })
})
