import { describe, expect, it, vi } from 'vitest'
import { type ApiAttention, type ApiInProgressTrips, type ApiOpenOrders, type ApiToday, toDashboard } from './coordinatorDashboardApi'

/** A Colombo wall-clock time (UTC+05:30) as the API's ISO UTC. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const now = new Date(colombo('2026-12-16', '10:00'))

const order = (orderNumber: string, status: string, paymentStatus: string, extra: Partial<ApiOpenOrders['items'][number]> = {}) => ({
  orderNumber,
  submittedAt: colombo('2026-12-16', '07:00'),
  customerName: 'Kandy Builders',
  pickupCity: 'Kandy',
  destinationCity: 'Colombo 03',
  status,
  paymentStatus,
  quotation: null,
  ...extra,
})

const orders: ApiOpenOrders = {
  items: [
    order('ORD-1050', 'pending-review', 'not-due', { submittedAt: colombo('2026-12-16', '09:30') }),
    order('ORD-1049', 'quoted', 'not-due', {
      quotation: { total: 31410, sentAt: colombo('2026-12-15', '18:55'), validUntil: colombo('2026-12-16', '10:55'), viewCount: 2 },
    }),
    order('ORD-1048', 'quoted', 'not-due', {
      quotation: { total: 20000, sentAt: null, validUntil: colombo('2026-12-17', '10:00'), viewCount: 0 },
    }),
    order('ORD-1045', 'accepted', 'paid', {
      quotation: { total: 85000, sentAt: null, validUntil: colombo('2026-12-14', '10:00'), viewCount: 1 },
    }),
    order('ORD-1044', 'trip-scheduled', 'paid', {
      quotation: { total: 15000, sentAt: null, validUntil: colombo('2026-12-14', '10:00'), viewCount: 1 },
    }),
    order('ORD-1040', 'pending-review', 'not-due', { submittedAt: colombo('2026-12-16', '04:10') }),
  ],
  tabCounts: { 'needs-quotation': 2 },
}

const trips: ApiInProgressTrips = {
  items: [
    { tripNumber: 'TRP-2301', route: 'Kandy → Colombo 03', startedAt: colombo('2026-12-16', '08:40'), driver: { name: 'Kasun Jayasinghe' } },
    { tripNumber: 'TRP-2299', route: 'Galle → Colombo', startedAt: colombo('2026-12-15', '17:05'), driver: { name: 'Ruwan Silva' } },
  ],
  counts: { inProgress: 2 },
}

const attention: ApiAttention = { attention: [{ kind: 'not-started' }, { kind: 'odometer-missing' }] }

const booking = (from: string, to: string) => ({ start: colombo('2026-12-16', from), end: colombo('2026-12-16', to) })

const today: ApiToday = {
  vehicles: [
    { vehicleType: 'heavy-9', status: 'available', bookings: [booking('08:00', '12:00')] },
    { vehicleType: 'heavy-9', status: 'available', bookings: [booking('12:00', '16:00')] },
    { vehicleType: 'light-5', status: 'available', bookings: [] },
    { vehicleType: 'heavy-14', status: 'under-maintenance', bookings: [] },
  ],
  drivers: [
    { licenceClass: 'heavy', licenceValid: true, bookings: [booking('08:00', '12:00')] },
    { licenceClass: 'heavy-trailer', licenceValid: true, bookings: [] },
    { licenceClass: 'light-lorry', licenceValid: true, bookings: [] },
    { licenceClass: 'heavy', licenceValid: false, bookings: [] },
  ],
}

describe('toDashboard', () => {
  // "yesterday" in the labels is relative to the real clock.
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(now)
  const dashboard = toDashboard(orders, trips, attention, today, now)
  vi.useRealTimers()

  it('counts the orders to quote and how long the oldest has waited', () => {
    expect(dashboard.ordersToQuote).toBe(2)
    expect(dashboard.oldestOrderWaitingHours).toBe(5)
  })

  it('lists only quotations expiring within 2 hours', () => {
    expect(dashboard.expiringQuotations).toEqual([
      {
        orderId: 'ORD-1049',
        sentLabel: 'Sent yesterday, 18:55',
        customerName: 'Kandy Builders',
        route: 'Kandy → Colombo 03',
        amount: 31410,
        timesOpened: 2,
        expiresInMinutes: 55,
      },
    ])
  })

  it('lists orders waiting for the next step, newest first, with paid accepted orders as "paid"', () => {
    expect(dashboard.waitingOrders.map((o) => [o.orderId, o.status])).toEqual([
      ['ORD-1050', 'pending-review'],
      ['ORD-1049', 'quoted'],
      ['ORD-1048', 'quoted'],
      ['ORD-1045', 'paid'],
      ['ORD-1040', 'pending-review'],
    ])
  })

  it('sums the quoted totals of open orders by payment status', () => {
    expect(dashboard.payments).toEqual([{ status: 'paid', orderCount: 2, amount: 100000 }])
  })

  it('shows trips in progress, latest start first', () => {
    expect(dashboard.tripsInProgress).toBe(2)
    expect(dashboard.tripsNotStartedOnTime).toBe(1)
    expect(dashboard.activeTrips).toEqual([
      { tripId: 'TRP-2301', route: 'Kandy → Colombo 03', startedAt: '08:40', driverName: 'Kasun Jayasinghe' },
      { tripId: 'TRP-2299', route: 'Galle → Colombo', startedAt: '15 Dec 17:05', driverName: 'Ruwan Silva' },
    ])
  })

  it('counts vehicles and drivers free right now', () => {
    expect(dashboard.vehicles).toEqual({
      free: 2,
      total: 4,
      inMaintenance: 1,
      breakdown: [
        { label: 'Heavy 9 t', count: 1 },
        { label: 'Light 5 t', count: 1 },
      ],
    })
    expect(dashboard.drivers).toEqual({
      free: 2,
      total: 4,
      breakdown: [
        { label: 'Heavy licence', count: 1 },
        { label: 'Light lorry licence', count: 1 },
      ],
    })
  })
})
