import { afterEach, describe, expect, it, vi } from 'vitest'
import { emptyDraft } from '../newOrderOptions'
import type { NewOrderDraft } from '../types'
import {
  colomboToIso,
  placedLabel,
  toMyOrdersResult,
  toOrderDetail,
  toOrderRow,
  toPlaceOrderRequest,
  toWizardErrors,
  weightLabel,
  type ApiCustomerOrderDetail,
  type ApiCustomerOrderListItem,
} from './customerOrdersMapping'

/** A Colombo (UTC+05:30) wall-clock time as the ISO UTC string the API sends. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

afterEach(() => {
  vi.useRealTimers()
})

const listItem: ApiCustomerOrderListItem = {
  orderNumber: 'ORD-1100',
  createdAt: colombo('2026-10-17', '10:42'),
  pickupCity: 'Nugegoda',
  destinationCity: 'Kurunegala',
  pickupAt: colombo('2026-10-21', '08:00'),
  cargoType: 'Ceramic tiles',
  packing: 'pallets',
  weightKg: 6200,
  unitsCount: 12,
  status: 'quoted',
  paymentStatus: 'awaiting-payment',
  amount: 31410,
}

/** A pending order; tests change status, payment and history. */
function detail(overrides: Partial<ApiCustomerOrderDetail> = {}): ApiCustomerOrderDetail {
  return {
    orderNumber: 'ORD-1100',
    status: 'pending-review',
    paymentStatus: 'not-due',
    createdAt: colombo('2026-10-15', '10:05'),
    customer: { companyName: 'Lanka Tiles PLC', contactName: 'Dilini Perera', contactPhone: null, contactEmail: 'dilini@lankatiles.lk' },
    pickup: { address: 'No. 82, Aluthmawatha Road', city: 'Colombo 15', contactName: 'Dilini Perera', contactPhone: '077 214 5590' },
    pickupAt: colombo('2026-10-21', '08:00'),
    destination: { address: 'Lanka Tiles showroom', city: 'Kurunegala', contactName: 'Chamara Bandara', contactPhone: null },
    deliverBy: colombo('2026-10-21', '15:00'),
    cargo: {
      cargoType: 'Ceramic tiles',
      packing: 'pallets',
      description: 'Floor tiles',
      weightKg: 9000,
      unitsCount: 18,
      unitsDetail: null,
      handling: ['fragile', 'keep-upright'],
      note: null,
    },
    amount: null,
    quotation: null,
    tripNumber: null,
    closedAt: null,
    history: [{ type: 'submitted', title: 'Order submitted', detail: null, occurredAt: colombo('2026-10-15', '10:05'), tone: 'neutral' }],
    ...overrides,
  }
}

const event = (type: ApiCustomerOrderDetail['history'][number]['type'], day: string, time: string, detailText: string | null = null) => ({
  type,
  title: 'API title',
  detail: detailText,
  occurredAt: colombo(day, time),
  tone: 'neutral',
})

describe('My orders', () => {
  it('maps a row to the labels the table shows', () => {
    expect(toOrderRow(listItem)).toEqual({
      orderId: 'ORD-1100',
      placedLabel: '17 Oct',
      route: 'Nugegoda → Kurunegala',
      cargo: 'Ceramic tiles · 6.2 t',
      pickupLabel: '21 Oct, 08:00',
      amount: 31410,
      status: 'quoted',
    })
  })

  it('shows today and yesterday with the time, in Sri Lankan time', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date(colombo('2026-10-20', '12:00')))

    expect(placedLabel(colombo('2026-10-20', '09:12'))).toBe('Today, 09:12')
    expect(placedLabel(colombo('2026-10-19', '16:40'))).toBe('Yesterday, 16:40')
    expect(placedLabel(colombo('2026-10-17', '10:42'))).toBe('17 Oct')
  })

  it('works out the page count from the total and page size', () => {
    const counts = { all: 15, 'pending-review': 2, quoted: 1, 'in-progress': 0, completed: 12, declined: 0 }
    const result = toMyOrdersResult({ items: [listItem], page: 2, pageSize: 7, totalCount: 15, tabCounts: counts })

    expect(result).toMatchObject({ total: 15, page: 2, pageCount: 3, tabCounts: counts })
    expect(toMyOrdersResult({ items: [], page: 1, pageSize: 7, totalCount: 0, tabCounts: counts }).pageCount).toBe(1)
  })

  it('formats weights in tonnes from 1,000 kg', () => {
    expect(weightLabel(8000)).toBe('8 t')
    expect(weightLabel(6200)).toBe('6.2 t')
    expect(weightLabel(800)).toBe('800 kg')
  })
})

describe('Order details', () => {
  it('maps a pending order: route, stops with contacts, cargo, no trip or payment', () => {
    const order = toOrderDetail(detail())

    expect(order).toMatchObject({
      orderId: 'ORD-1100',
      status: 'pending-review',
      placedLabel: '15 Oct, 10:05',
      route: 'Colombo 15 → Kurunegala',
      cargoSummary: '9 t ceramic tiles',
      amount: null,
      trip: null,
      payment: null,
    })
    expect(order.pickup).toEqual({
      address: 'No. 82, Aluthmawatha Road, Colombo 15',
      when: '21 Oct, 08:00',
      contact: 'Dilini Perera · 077 214 5590',
    })
    // No phone → "—"; a deadline on the pickup day shows the time only.
    expect(order.destination).toEqual({
      address: 'Lanka Tiles showroom, Kurunegala',
      when: 'Before 15:00',
      contact: 'Chamara Bandara · —',
    })
    expect(order.cargo).toEqual({ type: 'Ceramic tiles', weightKg: 9000, unitsLabel: 'Pallets', unitsCount: 18, handling: 'Fragile, keep upright' })
    expect(order.progress.map((s) => [s.id, s.state, s.caption])).toEqual([
      ['submitted', 'done', '15 Oct, 10:05'],
      ['quoted', 'current', 'Awaiting quote'],
      ['paid', 'upcoming', '—'],
      ['trip-scheduled', 'upcoming', '—'],
      ['in-progress', 'upcoming', '—'],
      ['completed', 'upcoming', '—'],
    ])
    expect(order.updates).toEqual([{ title: 'Order submitted', detail: 'By Dilini Perera', when: '15 Oct, 10:05', tone: 'neutral' }])
  })

  it('shows a later deadline with its day, and "—" without one or without handling', () => {
    const later = toOrderDetail(detail({ deliverBy: colombo('2026-10-22', '12:00') }))
    const none = toOrderDetail(detail({ deliverBy: null, cargo: { ...detail().cargo, handling: [] } }))

    expect(later.destination.when).toBe('22 Oct, before 12:00')
    expect(none.destination.when).toBe('—')
    expect(none.cargo.handling).toBe('—')
  })

  it('maps a trip in progress: trip number only, customer wording, newest first, no "opened" entries', () => {
    const order = toOrderDetail(
      detail({
        status: 'in-progress',
        paymentStatus: 'paid',
        amount: 27900,
        tripNumber: 'TRP-2202',
        history: [
          event('submitted', '2026-10-15', '10:05'),
          event('quotation-sent', '2026-10-15', '12:40'),
          event('quotation-opened', '2026-10-15', '13:00'),
          event('quotation-accepted', '2026-10-15', '14:20'),
          event('payment-received', '2026-10-15', '15:02'),
          event('trip-scheduled', '2026-10-15', '16:40', 'TRP-2202'),
          event('trip-started', '2026-10-21', '08:15', 'Saman Wijesinghe · WP LC-4410'),
        ],
      }),
    )

    expect(order.trip).toEqual({ tripId: 'TRP-2202', status: 'in-progress', vehicle: null, driver: null, window: null, started: '08:15' })
    expect(order.updates.map((u) => [u.title, u.detail])).toEqual([
      ['The driver started the trip', 'Saman Wijesinghe · WP LC-4410'],
      ['Trip scheduled', 'Vehicle and driver assigned by the coordinator'],
      ['Payment received', 'LKR 27,900 · online'],
      ['Fare quotation accepted', 'LKR 27,900'],
      ['Fare quotation received', 'LKR 27,900'],
      ['Order submitted', 'By Dilini Perera'],
    ])
    expect(order.updates.some((u) => u.title.includes('opened'))).toBe(false)
    expect(order.payment).toEqual({
      quotationAmount: 27900,
      paidOn: '15 Oct, 15:02',
      method: null,
      reference: null,
      status: 'paid',
    })
    expect(order.progress.map((s) => s.state)).toEqual(['done', 'done', 'done', 'done', 'current', 'upcoming'])
    expect(order.progress[4].caption).toBe('21 Oct, 08:15')
  })

  it('shows a failed payment as still due, so "Pay now" stays', () => {
    const order = toOrderDetail(detail({ status: 'accepted', paymentStatus: 'payment-failed', amount: 16200 }))

    expect(order.payment?.status).toBe('awaiting-payment')
    expect(order.progress[2]).toMatchObject({ state: 'current', caption: 'Awaiting payment' })
  })

  it('stops the stepper where a declined or cancelled order ended', () => {
    const declined = toOrderDetail(
      detail({ status: 'declined', amount: 68500, history: [event('submitted', '2026-10-20', '11:05'), event('quotation-declined', '2026-10-21', '09:40', 'Too expensive')] }),
    )
    const cancelled = toOrderDetail(
      detail({
        status: 'cancelled',
        paymentStatus: 'refunded',
        amount: 45600,
        history: [event('payment-received', '2026-10-17', '09:11'), event('cancelled', '2026-10-18', '17:05'), event('refund-pending', '2026-10-18', '17:06')],
      }),
    )

    expect(declined.progress[1]).toMatchObject({ state: 'stopped', caption: 'Declined 21 Oct' })
    expect(declined.updates[0]).toMatchObject({ title: 'You declined the quotation', detail: 'Too expensive' })
    expect(cancelled.progress[3]).toMatchObject({ state: 'stopped', caption: 'Cancelled 18 Oct' })
    expect(cancelled.updates[0]).toMatchObject({ title: 'Refund being processed', detail: 'LKR 45,600 back to your card', tone: 'pending' })
    expect(cancelled.payment).toMatchObject({ status: 'refunded', paidOn: '17 Oct, 09:11' })
  })
})

describe('New order request', () => {
  const draft: NewOrderDraft = {
    pickup: { address: ' No. 82, Aluthmawatha Road ', city: 'Colombo 15', date: '2026-12-20', time: '08:00', contactName: 'Dilini Perera', contactPhone: '077 214 5590' },
    destination: {
      address: 'Wakwella Road',
      city: 'Galle',
      deliverByDate: '',
      deliverByTime: '15:00',
      receiverName: 'Nadeesha Fernando',
      receiverPhone: '091 222 4410',
    },
    cargo: {
      cargoType: 'Ceramic tiles',
      packing: 'pallets',
      weightKg: '8,000',
      quantity: '16',
      unitSize: '1.2 × 1.0 m',
      description: ' ',
      handling: ['fragile', 'keep-upright'],
      noteForCoordinator: 'Call before arriving.',
    },
  }

  it('reads wizard times as Sri Lankan time', () => {
    expect(colomboToIso('2026-12-20', '08:00')).toBe('2026-12-20T02:30:00.000Z')
  })

  it('maps the wizard to the API request', () => {
    expect(toPlaceOrderRequest(draft)).toEqual({
      pickup: { address: 'No. 82, Aluthmawatha Road', city: 'Colombo 15', contactName: 'Dilini Perera', contactPhone: '077 214 5590' },
      pickupAt: '2026-12-20T02:30:00.000Z',
      destination: { address: 'Wakwella Road', city: 'Galle', contactName: 'Nadeesha Fernando', contactPhone: '091 222 4410' },
      // A time without a date is on the pickup day.
      deliverBy: '2026-12-20T09:30:00.000Z',
      cargo: {
        cargoType: 'Ceramic tiles',
        packing: 'pallets',
        weightKg: 8000,
        unitsCount: 16,
        unitsDetail: '1.2 × 1.0 m',
        description: null,
        handling: ['fragile', 'keep-upright'],
        note: 'Call before arriving.',
      },
    })
  })

  it('sends no deadline when none was given, and the end of the day for a date alone', () => {
    const none = { ...draft, destination: { ...draft.destination, deliverByTime: '' } }
    const dateOnly = { ...draft, destination: { ...draft.destination, deliverByDate: '2026-12-21', deliverByTime: '' } }

    expect(toPlaceOrderRequest(none).deliverBy).toBeNull()
    expect(toPlaceOrderRequest(dateOnly).deliverBy).toBe('2026-12-21T18:29:00.000Z')
  })

  it('sends null for a missing date instead of throwing (the API answers with a field error)', () => {
    const request = toPlaceOrderRequest(emptyDraft)

    expect(request.pickupAt).toBeNull()
    expect(request.deliverBy).toBeNull()
    expect(colomboToIso('2026-12-20', '')).toBeNull()
  })

  it('puts the API’s field errors on the wizard fields and keeps the rest apart', () => {
    const { fields, other } = toWizardErrors({
      pickupAt: ['The pickup time has already passed. Choose a later time.'],
      'destination.contactPhone': ['Enter a 10-digit number starting with 0, e.g. 077 214 5590.'],
      'cargo.unitsCount': ['Enter a whole number above 0.'],
      'cargo.unitsDetail': ['The length must be 100 characters or fewer.'],
      'cargo.note': ['Too long.'],
      'cargo.handling[1]': ['Use only: fragile, keep-upright…'],
    })

    expect(fields).toEqual({
      'pickup.time': 'The pickup time has already passed. Choose a later time.',
      'destination.receiverPhone': 'Enter a 10-digit number starting with 0, e.g. 077 214 5590.',
      'cargo.quantity': 'Enter a whole number above 0.',
      'cargo.unitSize': 'The length must be 100 characters or fewer.',
      'cargo.noteForCoordinator': 'Too long.',
    })
    expect(other).toEqual(['Use only: fragile, keep-upright…'])
  })
})
