import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from '@/services/apiClient'
import { downloadInvoice, getCustomerDashboard } from './customerDashboardApi'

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

describe('downloadInvoice', () => {
  it('downloads the invoice PDF through apiClient as Invoice_INV-….pdf', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:invoice')
    URL.revokeObjectURL = vi.fn()
    const names: string[] = []
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      names.push(this.download)
    })
    get.mockResolvedValue({ data: new Blob(['%PDF'], { type: 'application/pdf' }) })

    await downloadInvoice('INV-2026-000001')

    expect(get).toHaveBeenCalledWith('/customer/invoices/INV-2026-000001/pdf', { responseType: 'blob' })
    expect(names).toEqual(['Invoice_INV-2026-000001.pdf'])
    click.mockRestore()
  })

  it('says clearly when the invoice isn’t found', async () => {
    get.mockRejectedValue(new ApiError('Request failed', 404, new Blob(['{}']) as never))

    await expect(downloadInvoice('INV-2026-000009')).rejects.toMatchObject({
      status: 404,
      message: 'We couldn’t find invoice INV-2026-000009 in your account.',
    })
  })
})
