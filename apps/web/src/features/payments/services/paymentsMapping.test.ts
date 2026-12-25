import { describe, expect, it } from 'vitest'
import { ApiError } from '@/services/apiClient'
import {
  invoiceDownloadError,
  invoiceFileName,
  paymentErrorMessage,
  toInvoicePreview,
  toHistoryRow,
  toPaymentHistoryResult,
  toPaymentResult,
  toPaymentSummary,
  type ApiOrderForInvoice,
  type ApiPaymentHistory,
  type ApiPaymentStatusResponse,
  type ApiQuotationForPayment,
} from './paymentsMapping'

/** An instant given in Sri Lankan time. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const NOW = new Date(colombo('2026-12-23', '10:00'))

const quotation = (overrides: Partial<ApiQuotationForPayment> = {}): ApiQuotationForPayment => ({
  orderNumber: 'ORD-1103',
  total: 27660,
  validUntil: colombo('2026-12-24', '18:00'),
  orderStatus: 'accepted',
  paymentStatus: 'awaiting-payment',
  order: { pickup: { city: 'Nugegoda' }, pickupAt: colombo('2026-12-29', '08:00'), destination: { city: 'Kurunegala' } },
  ...overrides,
})

const payment = (overrides: Partial<ApiPaymentStatusResponse> = {}): ApiPaymentStatusResponse => ({
  paymentNumber: 'PAY-2026-000123',
  orderNumber: 'ORD-1103',
  status: 'succeeded',
  amount: 27660,
  currency: 'LKR',
  method: 'VISA',
  cardLast4: '1292',
  reference: '320025071278',
  failureReason: null,
  createdAt: colombo('2026-12-23', '09:58'),
  completedAt: colombo('2026-12-23', '10:01'),
  quotationValidUntil: colombo('2026-12-24', '18:00'),
  invoiceNumber: null,
  ...overrides,
})

const thrown = (fn: () => unknown) => {
  try {
    fn()
  } catch (error) {
    return error as ApiError
  }
  throw new Error('Expected an error')
}

describe('toPaymentSummary', () => {
  it('shows the accepted quotation in Sri Lankan time', () => {
    expect(toPaymentSummary(quotation(), NOW)).toEqual({
      orderId: 'ORD-1103',
      route: 'Nugegoda → Kurunegala',
      pickupLabel: 'Tue, 29 Dec, 08:00',
      quotationAmount: 27660,
      total: 27660,
      validUntilLabel: '24 Dec, 18:00',
    })
  })

  it('lets a failed payment be paid again', () => {
    expect(toPaymentSummary(quotation({ paymentStatus: 'payment-failed' }), NOW).total).toBe(27660)
  })

  it('refuses a paid order with a 409 that says so', () => {
    const error = thrown(() => toPaymentSummary(quotation({ paymentStatus: 'paid' }), NOW))
    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(409)
    expect(error.errorCode).toBe('payments.already_paid')
    expect(error.message).toBe('ORD-1103 is already paid. There is nothing more to pay.')
  })

  it('asks the customer to accept a quoted order first', () => {
    const error = thrown(() => toPaymentSummary(quotation({ orderStatus: 'quoted', paymentStatus: 'not-due' }), NOW))
    expect(error.status).toBe(409)
    expect(error.message).toBe('Accept the quotation for ORD-1103 first. Payment opens once you accept it.')
  })

  it('refuses a quotation past its validity (DI-47)', () => {
    const error = thrown(() => toPaymentSummary(quotation({ validUntil: colombo('2026-12-23', '09:00') }), NOW))
    expect(error.errorCode).toBe('payments.quotation_expired')
    expect(error.message).toBe('The quotation for ORD-1103 expired on 23 Dec, 09:00. The coordinator will send you a new one.')
  })
})

describe('paymentErrorMessage', () => {
  it('words the API errors for the customer', () => {
    expect(paymentErrorMessage('ORD-1103', 'payments.gateway_unavailable')).toMatch(/isn’t available right now/)
    expect(paymentErrorMessage('ORD-1103', 'payments.quotation_expired')).toBe(
      'The quotation for ORD-1103 expired. The coordinator will send you a new one.',
    )
    const notPayable = new ApiError('Conflict', 409, { errorCode: 'payments.not_payable', orderStatus: 'declined' })
    expect(paymentErrorMessage('ORD-1103', 'payments.not_payable', notPayable)).toBe(
      'You declined the quotation for ORD-1103. Ask the coordinator in chat for a new one.',
    )
  })

  it('keeps the server message for anything else', () => {
    expect(paymentErrorMessage('ORD-1103', 'validation_failed', new ApiError('Bad request', 400))).toBe('Bad request')
  })
})

describe('toPaymentResult', () => {
  it('maps a successful payment', () => {
    expect(toPaymentResult(payment())).toEqual({
      paymentId: 'PAY-2026-000123',
      orderId: 'ORD-1103',
      status: 'success',
      amount: 27660,
      cardLast4: '1292',
      reference: '320025071278',
      dateLabel: '23 Dec 2026, 10:01',
      failureReason: null,
      validUntilLabel: '24 Dec, 18:00',
      invoiceId: null,
    })
  })

  it('keeps a pending payment pending and dates it by when it started', () => {
    const result = toPaymentResult(payment({ status: 'pending', completedAt: null, cardLast4: null, reference: null }))
    expect(result).toMatchObject({ status: 'pending', dateLabel: '23 Dec 2026, 09:58', reference: null })
  })

  it.each([
    ['failed', 'Insufficient funds', 'Insufficient funds'],
    ['failed', null, 'The payment was declined.'],
    ['cancelled', 'You cancelled the payment.', 'You cancelled the payment.'],
    ['expired', null, 'The payment wasn’t completed.'],
    ['charged-back', null, 'This payment was reversed.'],
  ] as const)('shows %s as failed with a reason', (status, failureReason, reason) => {
    expect(toPaymentResult(payment({ status, failureReason }))).toMatchObject({ status: 'failed', failureReason: reason })
  })

  it('has no "valid until" when the API has none', () => {
    expect(toPaymentResult(payment({ quotationValidUntil: null })).validUntilLabel).toBeNull()
  })
})

describe('payment history', () => {
  const history: ApiPaymentHistory = {
    items: [
      {
        paymentNumber: 'PAY-2026-000124',
        orderNumber: 'ORD-1104',
        createdAt: colombo('2026-12-22', '16:40'),
        completedAt: colombo('2026-12-22', '16:42'),
        pickupCity: 'Colombo 15',
        destinationCity: 'Matara',
        amount: 41500,
        status: 'paid',
        reference: '320025071300',
        failureReason: null,
        invoiceNumber: null,
      },
      {
        paymentNumber: 'PAY-2026-000123',
        orderNumber: 'ORD-1103',
        createdAt: colombo('2026-12-21', '23:50'),
        completedAt: null,
        pickupCity: 'Nugegoda',
        destinationCity: 'Kurunegala',
        amount: 27660,
        status: 'failed',
        reference: null,
        failureReason: 'Insufficient funds',
        invoiceNumber: null,
      },
    ],
    page: 1,
    pageSize: 6,
    totalCount: 13,
    kpis: {
      paidThisMonth: { amount: 41500, count: 1 },
      lastPayment: { amount: 41500, orderNumber: 'ORD-1104', paidAt: colombo('2026-12-22', '16:42') },
      failedThisMonth: 1,
      paidThisYear: { amount: 250000, orderCount: 7 },
    },
  }

  it('shows rows with Sri Lankan dates and the route or the failure reason', () => {
    expect(toHistoryRow(history.items[0])).toEqual({
      paymentId: 'PAY-2026-000124',
      dateLabel: '22 Dec',
      timeLabel: '16:42',
      orderId: 'ORD-1104',
      routeOrReason: 'Colombo 15 → Matara',
      amount: 41500,
      reference: '320025071300',
      status: 'paid',
      invoiceId: null,
    })
    expect(toHistoryRow(history.items[1])).toMatchObject({ dateLabel: '21 Dec', timeLabel: '23:50', routeOrReason: 'Insufficient funds' })
  })

  it('pages, KPIs (month in Sri Lankan time) and no invoice while the API has none', () => {
    // 31 Dec 23:30 in Sri Lanka is still December there, though it's already 1 Jan in New Zealand.
    const result = toPaymentHistoryResult(history, new Date(colombo('2026-12-31', '23:30')))
    expect(result).toMatchObject({ total: 13, page: 1, pageCount: 3, defaultInvoiceId: null })
    expect(result.kpis).toEqual({
      monthLabel: 'December',
      paidThisMonth: { amount: 41500, count: 1 },
      lastPayment: { amount: 41500, orderId: 'ORD-1104', dateLabel: '22 Dec' },
      failedThisMonth: 1,
      paidThisYear: { amount: 250000, orderCount: 7 },
    })
  })
})

describe('invoices', () => {
  const payment: ApiPaymentStatusResponse = {
    paymentNumber: 'PAY-2026-000017',
    orderNumber: 'ORD-1103',
    status: 'succeeded',
    amount: 27660,
    currency: 'LKR',
    method: 'VISA',
    cardLast4: '1292',
    reference: '320027150501',
    failureReason: null,
    createdAt: '2026-12-31T18:40:00Z',
    // 00:15 on 1 Jan 2027 in Colombo.
    completedAt: '2026-12-31T18:45:00Z',
    quotationValidUntil: null,
    invoiceNumber: 'INV-2027-000001',
  }
  const order: ApiOrderForInvoice = {
    orderNumber: 'ORD-1103',
    customer: { companyName: 'Lanka Tiles PLC' },
    pickupAt: '2027-01-05T02:30:00Z',
    quotation: {
      lines: [
        { label: 'Base fare', detail: 'Colombo – Kandy, 115 km', amount: 18500 },
        { label: 'Load charge', detail: '5 t', amount: 3000 },
        { label: 'Tolls and fees', detail: null, amount: 6160 },
      ],
    },
  }

  it('fills the preview like the PDF: issued on the Sri Lankan payment date, our payment number as reference', () => {
    expect(toInvoicePreview(payment, order, 'paid')).toEqual({
      invoiceNumber: 'INV-2027-000001',
      issuedLabel: '1 Jan 2027',
      billedTo: 'Lanka Tiles PLC',
      orderId: 'ORD-1103',
      tripLabel: '5 Jan trip',
      lines: [
        { label: 'Base fare', amount: 18500 },
        { label: 'Load charge', amount: 3000 },
        { label: 'Tolls and fees', amount: 6160 },
      ],
      total: 27660,
      cardLast4: '1292',
      reference: 'PAY-2026-000017',
      status: 'paid',
    })
  })

  it('copes with no card number and no quotation lines', () => {
    const preview = toInvoicePreview({ ...payment, cardLast4: null }, { ...order, quotation: null }, 'refunded')

    expect(preview).toMatchObject({ cardLast4: null, lines: [], status: 'refunded' })
  })

  it('names the file after the invoice', () => {
    expect(invoiceFileName('INV-2026-000001')).toBe('Invoice_INV-2026-000001.pdf')
  })

  it('words a missing invoice clearly and keeps other errors', () => {
    expect(invoiceDownloadError('INV-2026-000009', new ApiError('Request failed', 404)).message).toBe(
      'We couldn’t find invoice INV-2026-000009 in your account.',
    )
    const server = new ApiError('Something broke', 500)
    expect(invoiceDownloadError('INV-2026-000009', server)).toBe(server)
  })
})
