import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { greeting } from '../format'
import { cargoSummary, firstName, placedLabel, toCustomerDashboard, tripWindow, type ApiCustomerDashboard } from './customerDashboardMapping'

/** An instant given in Sri Lankan time. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const NOW = new Date(colombo('2026-12-23', '10:00'))

const apiDashboard = (overrides: Partial<ApiCustomerDashboard> = {}): ApiCustomerDashboard => ({
  customer: { fullName: 'Dilini Perera', companyName: 'Lanka Tiles PLC' },
  kpis: { openOrders: 5, quotationsToReview: 2, tripsInProgress: 1, completedThisMonth: 3, completedThisMonthUnpaid: 0 },
  soonestQuotation: {
    orderNumber: 'ORD-1049',
    quotationNumber: 'QT-2026-0042',
    pickupCity: 'Nugegoda',
    destinationCity: 'Kurunegala',
    total: 31410,
    validUntil: colombo('2026-12-24', '18:00'),
  },
  latestOrders: [
    {
      orderNumber: 'ORD-1103',
      createdAt: colombo('2026-12-23', '09:12'),
      pickupCity: 'Colombo 15',
      destinationCity: 'Matara',
      cargoType: 'Tiles',
      weightKg: 8000,
      status: 'pending-review',
    },
    {
      orderNumber: 'ORD-1099',
      createdAt: colombo('2026-12-17', '14:00'),
      pickupCity: 'Nugegoda',
      destinationCity: 'Kandy',
      cargoType: 'Cement',
      weightKg: 6200,
      status: 'in-progress',
    },
  ],
  activeTrip: {
    orderNumber: 'ORD-1099',
    tripNumber: 'TRP-2202',
    pickupCity: 'Colombo',
    destinationCity: 'Kurunegala',
    assignedAt: colombo('2026-12-15', '16:40'),
    startedAt: colombo('2026-12-23', '08:15'),
    completedAt: null,
    vehiclePlate: 'WP LC-4410',
    driverName: 'Kasun Perera',
    plannedStart: colombo('2026-12-23', '08:00'),
    plannedEnd: colombo('2026-12-23', '13:00'),
  },
  recentPayments: [{ orderNumber: 'ORD-1040', paidAt: colombo('2026-12-15', '15:02'), amount: 27660, invoiceId: null }],
  ...overrides,
})

beforeEach(() => {
  vi.useFakeTimers()
  vi.setSystemTime(NOW)
})

afterEach(() => {
  vi.useRealTimers()
})

describe('toCustomerDashboard', () => {
  it('maps the whole dashboard with Sri Lankan labels', () => {
    expect(toCustomerDashboard(apiDashboard(), NOW)).toEqual({
      greetingName: 'Dilini',
      companyName: 'Lanka Tiles PLC',
      kpis: {
        openOrders: { value: 5, caption: 'Not yet completed' },
        quotationsToReview: { value: 2, caption: 'ORD-1049 · LKR 31,410' },
        tripsInProgress: { value: 1, caption: 'TRP-2202 started 08:15' },
        completedThisMonth: { value: 3, caption: 'All paid' },
      },
      quotationBanner: { orderId: 'ORD-1049', route: 'Nugegoda → Kurunegala', amount: 31410, validUntilLabel: '24 Dec, 18:00' },
      latestOrders: [
        { orderId: 'ORD-1103', dateLabel: 'Today, 09:12', route: 'Colombo 15 → Matara', cargoSummary: '8 t · tiles', status: 'pending-review' },
        { orderId: 'ORD-1099', dateLabel: '17 Dec', route: 'Nugegoda → Kandy', cargoSummary: '6.2 t · cement', status: 'in-progress' },
      ],
      activeTrip: {
        orderId: 'ORD-1099',
        tripId: 'TRP-2202',
        steps: [
          { label: 'Assigned', timeLabel: '15 Dec, 16:40', done: true },
          { label: 'Started by the driver', timeLabel: 'Today, 08:15', done: true },
          { label: 'Completed', timeLabel: 'Not yet', done: false },
        ],
        route: 'Colombo → Kurunegala',
        vehicle: 'WP LC-4410',
        driver: 'Kasun Perera',
        tripWindow: '08:00 – 13:00',
      },
      recentPayments: [{ orderId: 'ORD-1040', paidLabel: 'Paid 15 Dec', amount: 27660, invoiceId: null }],
    })
  })

  it('maps a company with no orders: zeros, nulls and empty lists', () => {
    const empty = toCustomerDashboard(
      apiDashboard({
        kpis: { openOrders: 0, quotationsToReview: 0, tripsInProgress: 0, completedThisMonth: 0, completedThisMonthUnpaid: 0 },
        soonestQuotation: null,
        latestOrders: [],
        activeTrip: null,
        recentPayments: [],
      }),
      NOW,
    )

    expect(empty.kpis).toEqual({
      openOrders: { value: 0, caption: 'Not yet completed' },
      quotationsToReview: { value: 0, caption: 'Nothing to review' },
      tripsInProgress: { value: 0, caption: 'No trip on the road' },
      completedThisMonth: { value: 0, caption: 'None yet this month' },
    })
    expect(empty).toMatchObject({ quotationBanner: null, latestOrders: [], activeTrip: null, recentPayments: [] })
  })

  it('counts completed orders still awaiting payment', () => {
    const dashboard = toCustomerDashboard(
      apiDashboard({ kpis: { openOrders: 0, quotationsToReview: 0, tripsInProgress: 0, completedThisMonth: 3, completedThisMonthUnpaid: 2 } }),
      NOW,
    )
    expect(dashboard.kpis.completedThisMonth.caption).toBe('2 awaiting payment')
  })

  it('keeps a trip the API only partly knows, and names it by the order before it starts', () => {
    const dashboard = toCustomerDashboard(
      apiDashboard({
        activeTrip: {
          orderNumber: 'ORD-1099',
          tripNumber: null,
          pickupCity: 'Colombo',
          destinationCity: 'Kurunegala',
          assignedAt: null,
          startedAt: null,
          completedAt: null,
          vehiclePlate: null,
          driverName: null,
          plannedStart: null,
          plannedEnd: null,
        },
      }),
      NOW,
    )

    expect(dashboard.activeTrip).toMatchObject({ tripId: null, vehicle: null, driver: null, tripWindow: null })
    expect(dashboard.activeTrip?.steps.every((step) => !step.done && step.timeLabel === 'Not yet')).toBe(true)
    expect(dashboard.kpis.tripsInProgress.caption).toBe('ORD-1099')
  })
})

describe('labels', () => {
  it('takes the first name, whatever the spacing', () => {
    expect(firstName('  Dilini   Perera ')).toBe('Dilini')
    expect(firstName('Nimal')).toBe('Nimal')
  })

  it('writes cargo like My orders', () => {
    expect(cargoSummary('Tiles', 8000)).toBe('8 t · tiles')
    expect(cargoSummary('Furniture', 800)).toBe('800 kg · furniture')
  })

  it('dates recent orders with a time and older ones by day', () => {
    expect(placedLabel(colombo('2026-12-22', '16:40'))).toBe('Yesterday, 16:40')
    expect(placedLabel(colombo('2026-12-01', '16:40'))).toBe('1 Dec')
  })

  it('writes the trip window by day, in Sri Lankan time', () => {
    expect(tripWindow(colombo('2026-12-23', '08:00'), colombo('2026-12-23', '13:00'), NOW)).toBe('08:00 – 13:00')
    expect(tripWindow(colombo('2026-12-26', '08:00'), colombo('2026-12-26', '13:00'), NOW)).toBe('26 Dec, 08:00 – 13:00')
    expect(tripWindow(colombo('2026-12-26', '20:00'), colombo('2026-12-27', '02:00'), NOW)).toBe('26 Dec, 20:00 – 27 Dec, 02:00')
    expect(tripWindow(null, colombo('2026-12-26', '13:00'), NOW)).toBeNull()
  })

  it('greets by the Sri Lankan hour, not the browser’s', () => {
    // 06:00 UTC is 11:30 in Colombo.
    expect(greeting(new Date('2026-12-23T06:00:00Z'))).toBe('Good morning')
    expect(greeting(new Date(colombo('2026-12-23', '12:00')))).toBe('Good afternoon')
    expect(greeting(new Date(colombo('2026-12-23', '17:00')))).toBe('Good evening')
  })
})
