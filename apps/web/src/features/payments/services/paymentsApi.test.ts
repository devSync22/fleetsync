import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from '@/services/apiClient'
import {
  downloadInvoice,
  getInvoicePreview,
  getPaymentHistory,
  getPaymentResult,
  getPaymentSummary,
  PAYMENT_HISTORY_PAGE_SIZE,
  startCheckout,
} from './paymentsApi'

vi.mock('@/services/apiClient', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/services/apiClient')>()),
  apiClient: { get: vi.fn(), post: vi.fn() },
}))

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

const problem = (status: number, errorCode: string, extra: Record<string, unknown> = {}) =>
  new ApiError('Server message', status, { errorCode, ...extra })

beforeEach(() => {
  vi.clearAllMocks()
})

describe('getPaymentSummary', () => {
  it('reads the order’s quotation', async () => {
    get.mockResolvedValue({
      data: {
        orderNumber: 'ORD-1103',
        total: 27660,
        validUntil: '2099-01-01T00:00:00Z',
        orderStatus: 'accepted',
        paymentStatus: 'awaiting-payment',
        order: { pickup: { city: 'Nugegoda' }, pickupAt: '2026-12-29T02:30:00Z', destination: { city: 'Kurunegala' } },
      },
    })

    const summary = await getPaymentSummary('ORD-1103')

    expect(get).toHaveBeenCalledWith('/customer/orders/ORD-1103/quotation')
    expect(summary).toMatchObject({ orderId: 'ORD-1103', total: 27660, route: 'Nugegoda → Kurunegala' })
  })

  it('turns "no quotation yet" into a 409 with nothing to pay', async () => {
    get.mockRejectedValue(problem(404, 'orders.no_quotation'))

    await expect(getPaymentSummary('ORD-1103')).rejects.toMatchObject({
      status: 409,
      message: 'There is no quotation for ORD-1103 yet, so there is nothing to pay.',
    })
  })

  it('keeps an unknown order a 404', async () => {
    get.mockRejectedValue(problem(404, 'orders.not_found'))

    await expect(getPaymentSummary('ORD-9999')).rejects.toMatchObject({
      status: 404,
      message: 'We couldn’t find order ORD-9999 in your account.',
    })
  })
})

describe('startCheckout', () => {
  it('starts the checkout and returns the signed PayHere payload', async () => {
    const checkout = { sandbox: true, merchant_id: '1211149', order_id: 'PAY-2026-000123', amount: '27660.00', hash: 'ABC' }
    post.mockResolvedValue({ data: { paymentNumber: 'PAY-2026-000123', orderNumber: 'ORD-1103', status: 'pending', checkout } })

    await expect(startCheckout('ORD-1103')).resolves.toEqual({ paymentNumber: 'PAY-2026-000123', checkout })
    expect(post).toHaveBeenCalledWith('/customer/orders/ORD-1103/payments')
  })

  it.each([
    [409, 'payments.already_paid', {}, 'ORD-1103 is already paid. There is nothing more to pay.'],
    [409, 'payments.not_payable', { orderStatus: 'quoted' }, 'Accept the quotation for ORD-1103 first. Payment opens once you accept it.'],
    [409, 'payments.quotation_expired', {}, 'The quotation for ORD-1103 expired. The coordinator will send you a new one.'],
    [503, 'payments.gateway_unavailable', {}, 'Online payment isn’t available right now. No money was taken. Please try again later.'],
  ])('shows %i %s clearly', async (status, errorCode, extra, message) => {
    post.mockRejectedValue(problem(status, errorCode, extra))

    await expect(startCheckout('ORD-1103')).rejects.toMatchObject({ status, errorCode, message })
  })
})

describe('getPaymentResult', () => {
  it('asks the API for the payment, whatever the return URL said', async () => {
    get.mockResolvedValue({
      data: {
        paymentNumber: 'PAY-2026-000123',
        orderNumber: 'ORD-1103',
        status: 'pending',
        amount: 27660,
        currency: 'LKR',
        method: null,
        cardLast4: null,
        reference: null,
        failureReason: null,
        createdAt: '2026-12-23T04:28:00Z',
        completedAt: null,
        quotationValidUntil: null,
        invoiceNumber: null,
      },
    })

    await expect(getPaymentResult('PAY-2026-000123')).resolves.toMatchObject({ status: 'pending', orderId: 'ORD-1103' })
    expect(get).toHaveBeenCalledWith('/customer/payments/PAY-2026-000123')
  })

  it('says which payment wasn’t found', async () => {
    get.mockRejectedValue(problem(404, 'payments.not_found'))

    await expect(getPaymentResult('PAY-2026-000999')).rejects.toMatchObject({
      status: 404,
      message: 'We couldn’t find payment PAY-2026-000999 in your account.',
    })
  })
})

describe('getPaymentHistory', () => {
  it('sends the filters and page', async () => {
    get.mockResolvedValue({
      data: {
        items: [],
        page: 2,
        pageSize: PAYMENT_HISTORY_PAGE_SIZE,
        totalCount: 7,
        kpis: { paidThisMonth: { amount: 0, count: 0 }, lastPayment: null, failedThisMonth: 0, paidThisYear: { amount: 0, orderCount: 0 } },
      },
    })

    const result = await getPaymentHistory({ status: 'paid', period: 'this-year', page: 2 })

    expect(get).toHaveBeenCalledWith('/customer/payments', {
      params: { status: 'paid', period: 'this-year', page: 2, pageSize: PAYMENT_HISTORY_PAGE_SIZE },
    })
    expect(result).toMatchObject({ page: 2, pageCount: 2, total: 7 })
    expect(result.kpis.lastPayment).toBeNull()
  })
})

describe('invoices', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:invoice')
    URL.revokeObjectURL = vi.fn()
  })

  it('downloads the PDF through apiClient and names it after the invoice', async () => {
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    const names: string[] = []
    click.mockImplementation(function (this: HTMLAnchorElement) {
      names.push(this.download)
    })
    get.mockResolvedValue({ data: new Blob(['%PDF'], { type: 'application/pdf' }) })

    await downloadInvoice('INV-2026-000001')

    expect(get).toHaveBeenCalledWith('/customer/invoices/INV-2026-000001/pdf', { responseType: 'blob' })
    expect(names).toEqual(['Invoice_INV-2026-000001.pdf'])
    click.mockRestore()
  })

  it('says clearly when the invoice isn’t found', async () => {
    get.mockRejectedValue(new ApiError('Request failed', 404, new Blob(['{"errorCode":"payments.invoice_not_found"}']) as never))

    await expect(downloadInvoice('INV-2026-000009')).rejects.toMatchObject({
      status: 404,
      message: 'We couldn’t find invoice INV-2026-000009 in your account.',
    })
  })

  it('keeps the connection wording when the API can’t be reached', async () => {
    get.mockRejectedValue(new ApiError('Check your internet connection and try again.', 0))

    await expect(downloadInvoice('INV-2026-000001')).rejects.toMatchObject({
      status: 0,
      message: 'Check your internet connection and try again.',
    })
  })

  it('builds the preview from the payment and its order', async () => {
    get.mockImplementation(async (url: string) => {
      if (url.startsWith('/customer/payments/')) {
        return {
          data: {
            paymentNumber: 'PAY-2026-000017',
            orderNumber: 'ORD-1103',
            status: 'succeeded',
            amount: 27660,
            currency: 'LKR',
            method: 'VISA',
            cardLast4: '1292',
            reference: '320027150501',
            failureReason: null,
            createdAt: '2026-12-24T08:31:00Z',
            completedAt: '2026-12-24T08:35:00Z',
            quotationValidUntil: null,
            invoiceNumber: 'INV-2026-000001',
          },
        }
      }
      return {
        data: {
          orderNumber: 'ORD-1103',
          customer: { companyName: 'Lanka Tiles PLC' },
          pickupAt: '2027-01-05T02:30:00Z',
          quotation: { lines: [{ label: 'Base fare', detail: 'Colombo – Kandy', amount: 27660 }] },
        },
      }
    })

    const preview = await getInvoicePreview({ paymentId: 'PAY-2026-000017', orderId: 'ORD-1103', status: 'paid' })

    expect(get).toHaveBeenCalledWith('/customer/payments/PAY-2026-000017')
    expect(get).toHaveBeenCalledWith('/customer/orders/ORD-1103')
    expect(preview).toMatchObject({ invoiceNumber: 'INV-2026-000001', billedTo: 'Lanka Tiles PLC', reference: 'PAY-2026-000017' })
  })
})
