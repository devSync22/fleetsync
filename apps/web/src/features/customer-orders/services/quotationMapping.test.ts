import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import {
  quotationErrorMessage,
  sentAtLabel,
  toCustomerQuotation,
  toQuotationListResult,
  toQuotationRow,
  toQuotationStatus,
  validUntilLabel,
  vehicleLabel,
  type ApiCustomerQuotation,
  type ApiCustomerQuotationListItem,
} from './quotationMapping'

/** A Colombo (UTC+05:30) wall-clock time as the ISO UTC string the API sends. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

// "Today" is 20 Oct 2026 in Colombo for every test, so labels never depend on when the tests run.
beforeEach(() => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(colombo('2026-10-20', '12:00')))
})

afterEach(() => {
  vi.useRealTimers()
})

/** A sent quotation for ORD-1049, as in the Figma frame; tests change what they need. */
function quotation(overrides: Partial<ApiCustomerQuotation> = {}): ApiCustomerQuotation {
  return {
    orderNumber: 'ORD-1049',
    quotationNumber: 'QT-2026-0012',
    status: 'sent',
    vehicleType: 'heavy-9',
    lines: [
      { kind: 'distance', label: 'Distance charge', detail: '96 km × LKR 210', amount: 20160 },
      { kind: 'other', label: 'Tolls and fees', detail: null, amount: 1250 },
    ],
    total: 21410,
    validUntil: colombo('2026-10-21', '18:00'),
    messageToCustomer: 'Includes unloading at the yard.',
    sentAt: colombo('2026-10-20', '11:20'),
    sentBy: { name: 'Nimal Perera', role: 'Operational Coordinator' },
    respondedAt: null,
    declineReason: null,
    orderStatus: 'quoted',
    paymentStatus: 'awaiting-payment',
    order: {
      pickup: { address: 'No. 215, Nawala Road', city: 'Nugegoda', contactName: 'Dilini Perera', contactPhone: '077 214 5590' },
      pickupAt: colombo('2026-10-23', '08:00'),
      destination: { address: 'Distribution Yard', city: 'Kurunegala', contactName: null, contactPhone: null },
      deliverBy: colombo('2026-10-23', '15:00'),
      cargo: {
        cargoType: 'Ceramic tiles',
        packing: 'pallets',
        description: 'Floor tiles',
        weightKg: 6200,
        unitsCount: 12,
        unitsDetail: null,
        handling: ['fragile', 'keep-upright'],
        note: null,
      },
    },
    ...overrides,
  }
}

const listItem: ApiCustomerQuotationListItem = {
  orderNumber: 'ORD-1049',
  quotationNumber: 'QT-2026-0012',
  pickupCity: 'Nugegoda',
  destinationCity: 'Kurunegala',
  sentAt: colombo('2026-10-20', '11:20'),
  validUntil: colombo('2026-10-21', '18:00'),
  total: 21410,
  status: 'sent',
  paymentStatus: 'awaiting-payment',
}

describe('labels', () => {
  it('calls a sent quotation "awaiting" and keeps the answered ones', () => {
    expect(toQuotationStatus('sent')).toBe('awaiting')
    expect(toQuotationStatus('accepted')).toBe('accepted')
    expect(toQuotationStatus('declined')).toBe('declined')
    expect(toQuotationStatus('expired')).toBe('expired')
  })

  it('writes the sent time for use inside a sentence', () => {
    expect(sentAtLabel(colombo('2026-10-20', '11:20'))).toBe('today at 11:20')
    expect(sentAtLabel(colombo('2026-10-19', '16:40'))).toBe('yesterday at 16:40')
    expect(sentAtLabel(colombo('2026-10-17', '09:30'))).toBe('17 Oct at 09:30')
    expect(sentAtLabel(null)).toBe('—')
  })

  it('writes the validity in Sri Lankan time with the weekday', () => {
    // 12:30 UTC is 18:00 in Colombo.
    expect(validUntilLabel('2026-10-20T12:30:00Z')).toBe('Tue, 20 Oct 2026 at 18:00')
  })

  it('names the vehicle class like the coordinator screens', () => {
    expect(vehicleLabel('heavy-9')).toBe('Heavy truck · up to 9 t')
    expect(vehicleLabel('light-5')).toBe('Light truck · up to 5 t')
    expect(vehicleLabel('heavy-14')).toBe('Heavy truck · up to 14 t')
  })
})

describe('toCustomerQuotation', () => {
  it('maps a sent quotation to the Fare quotation page', () => {
    const page = toCustomerQuotation(quotation())

    expect(page).toMatchObject({
      orderId: 'ORD-1049',
      status: 'awaiting',
      sentBy: 'Nimal Perera',
      sentByRole: 'Operational Coordinator',
      sentAtLabel: 'today at 11:20',
      validUntilLabel: 'Wed, 21 Oct 2026 at 18:00',
      vehicleLabel: 'Heavy truck · up to 9 t',
      total: 21410,
      coordinatorMessage: 'Includes unloading at the yard.',
      messageMeta: 'Nimal Perera · today, 11:20',
      paymentDue: false,
    })
    expect(page.lines).toEqual([
      { label: 'Distance charge', detail: '96 km × LKR 210', amount: 20160 },
      { label: 'Tolls and fees', detail: '', amount: 1250 },
    ])
    expect(page.decidedAtLabel).toBeUndefined()
    expect(page.declineReason).toBeUndefined()
  })

  it('shows the order it was quoted for with the Order details wording', () => {
    const { order } = toCustomerQuotation(quotation())

    expect(order.pickup).toEqual({
      address: 'No. 215, Nawala Road, Nugegoda',
      when: '23 Oct, 08:00',
      contact: 'Dilini Perera · 077 214 5590',
    })
    expect(order.destination).toEqual({ address: 'Distribution Yard, Kurunegala', when: 'Before 15:00', contact: undefined })
    expect(order.cargo).toEqual({ type: 'Ceramic tiles', weightKg: 6200, unitsLabel: 'Pallets', unitsCount: 12, handling: 'Fragile, keep upright' })
  })

  it('has no sender when the coordinator account is unknown, and no message without one', () => {
    const page = toCustomerQuotation(quotation({ sentBy: null, messageToCustomer: null }))

    expect(page.sentBy).toBeNull()
    expect(page.sentByRole).toBeNull()
    expect(page.coordinatorMessage).toBe('')
    expect(page.messageMeta).toBe('today, 11:20')
  })

  it('is due for payment once accepted and not yet paid', () => {
    const accepted = toCustomerQuotation(
      quotation({ status: 'accepted', orderStatus: 'accepted', respondedAt: colombo('2026-10-20', '12:05') }),
    )
    const paid = toCustomerQuotation(quotation({ status: 'accepted', orderStatus: 'accepted', paymentStatus: 'paid' }))
    const failed = toCustomerQuotation(quotation({ status: 'accepted', orderStatus: 'accepted', paymentStatus: 'payment-failed' }))

    expect(accepted).toMatchObject({ status: 'accepted', paymentDue: true, decidedAtLabel: 'Today, 12:05' })
    expect(paid.paymentDue).toBe(false)
    expect(failed.paymentDue).toBe(true)
  })

  it('keeps the decline reason and when it was given', () => {
    const page = toCustomerQuotation(
      quotation({
        status: 'declined',
        orderStatus: 'declined',
        paymentStatus: 'no-payment',
        respondedAt: colombo('2026-10-19', '16:40'),
        declineReason: 'Above our budget.',
      }),
    )

    expect(page).toMatchObject({ status: 'declined', decidedAtLabel: 'Yesterday, 16:40', declineReason: 'Above our budget.', paymentDue: false })
  })
})

describe('Quotations list', () => {
  it('maps a row with the route, sent time and short validity', () => {
    expect(toQuotationRow(listItem)).toEqual({
      orderId: 'ORD-1049',
      route: 'Nugegoda → Kurunegala',
      sentAtLabel: 'today at 11:20',
      validUntilLabel: '21 Oct, 18:00',
      amount: 21410,
      status: 'awaiting',
      paid: false,
    })
  })

  it('marks accepted quotations of paid orders as paid', () => {
    expect(toQuotationRow({ ...listItem, status: 'accepted', paymentStatus: 'paid' })).toMatchObject({ status: 'accepted', paid: true })
  })

  it('works out the page count and the soonest awaiting quotation', () => {
    const tabCounts = { awaiting: 2, accepted: 9, declined: 1, expired: 3, all: 15 }

    const result = toQuotationListResult({
      items: [listItem],
      page: 2,
      pageSize: 7,
      totalCount: 9,
      tabCounts,
      soonestAwaiting: { orderNumber: 'ORD-1049', validUntil: colombo('2026-10-21', '18:00') },
    })

    expect(result).toMatchObject({ total: 9, page: 2, pageCount: 2, tabCounts })
    expect(result.items).toHaveLength(1)
    expect(result.soonestAwaiting).toEqual({ orderId: 'ORD-1049', validUntilLabel: '21 Oct, 18:00' })
  })

  it('has one page and no banner for an empty tab', () => {
    const result = toQuotationListResult({
      items: [],
      page: 1,
      pageSize: 7,
      totalCount: 0,
      tabCounts: { awaiting: 0, accepted: 0, declined: 0, expired: 0, all: 0 },
      soonestAwaiting: null,
    })

    expect(result).toMatchObject({ items: [], pageCount: 1, soonestAwaiting: null })
  })
})

describe('quotationErrorMessage', () => {
  it('explains an expired quotation', () => {
    const error = new ApiError('The quotation has expired.', 409, { errorCode: 'orders.quotation_expired' })

    expect(quotationErrorMessage(error, 'ORD-1049')).toMatch(/^This quotation has expired.*ORD-1049/)
  })

  it('says which answer was already given', () => {
    const accepted = new ApiError('Already answered.', 409, { errorCode: 'orders.quotation_answered', quotationStatus: 'accepted' })
    const declined = new ApiError('Already answered.', 409, { errorCode: 'orders.quotation_answered', quotationStatus: 'declined' })

    expect(quotationErrorMessage(accepted, 'ORD-1049')).toBe('You have already accepted this quotation, so it can’t be declined.')
    expect(quotationErrorMessage(declined, 'ORD-1049')).toMatch(/^You have already declined this quotation/)
  })

  it('keeps the server message for other errors', () => {
    const error = new ApiError('Order ORD-1049 can’t be answered now.', 409, { errorCode: 'orders.invalid_transition' })

    expect(quotationErrorMessage(error, 'ORD-1049')).toBe('Order ORD-1049 can’t be answered now.')
  })
})
