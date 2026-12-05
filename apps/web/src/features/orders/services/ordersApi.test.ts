import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { getOrderDetail, getSentQuotation, getSubmittedOrders, sendQuotation } from './ordersApi'

vi.mock('@/services/apiClient', () => ({
  apiClient: { get: vi.fn(), put: vi.fn(), post: vi.fn() },
}))

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

/** 08:00 in Colombo (UTC+05:30) on the given ISO day. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const listItem = {
  orderNumber: 'ORD-1043',
  submittedAt: colombo('2026-10-17', '07:30'),
  customerName: 'Lanka Tiles PLC',
  pickupCity: 'Colombo',
  destinationCity: 'Kandy',
  pickupAt: colombo('2026-10-19', '06:30'),
  cargoType: 'pallets',
  cargoDescription: 'Ceramic tiles',
  unitsCount: 16,
  weightKg: 8000,
  status: 'completed',
  paymentStatus: 'paid',
  quotation: null,
  tripNumber: 'TRP-2190',
  closedAt: colombo('2026-10-19', '11:40'),
}

const quotation = {
  quotationNumber: 'QT-2026-0001',
  status: 'sent',
  vehicleType: 'heavy-9',
  lines: [
    { kind: 'distance', label: 'Distance charge', detail: '96 km × LKR 210', amount: 20160 },
    { kind: 'load', label: 'Load charge', detail: '6.2 t', amount: 4500 },
  ],
  total: 24660,
  validUntil: colombo('2026-10-21', '18:00'),
  messageToCustomer: null,
  sentAt: colombo('2026-10-17', '15:10'),
  respondedAt: null,
  declineReason: null,
  viewCount: 0,
  firstViewedAt: null,
  lastViewedAt: null,
}

beforeEach(() => vi.clearAllMocks())

describe('getSubmittedOrders', () => {
  it('asks the API for one page of the tab with the filters, leaving out the empty ones', async () => {
    get.mockResolvedValue({ data: { items: [], page: 2, pageSize: 20, totalCount: 0, tabCounts: {} } })

    await getSubmittedOrders({ tab: 'quoted', search: '  matale ', pickupDate: '', payment: 'any', page: 2 })

    expect(get).toHaveBeenCalledWith('/orders', {
      params: { tab: 'quoted', search: 'matale', pickupDate: undefined, payment: undefined, page: 2, pageSize: 20 },
    })
  })

  it('turns a closed order into the row the table shows', async () => {
    get.mockResolvedValue({
      data: { items: [listItem], page: 1, pageSize: 20, totalCount: 1, tabCounts: { closed: 1 } },
    })

    const { items } = await getSubmittedOrders({ tab: 'closed', search: '', pickupDate: '', payment: 'any', page: 1 })

    expect(items[0]).toMatchObject({
      orderId: 'ORD-1043',
      route: 'Colombo → Kandy',
      routeNote: 'Delivered 19 Oct, 11:40',
      cargo: 'Ceramic tiles · 16 pallets',
      cargoAmount: '8 t',
      status: 'completed',
      payment: 'paid',
      tripId: 'TRP-2190',
    })
  })
})

describe('getOrderDetail', () => {
  const detail = {
    orderNumber: 'ORD-1049',
    status: 'pending-review',
    paymentStatus: 'not-due',
    submittedAt: colombo('2026-10-20', '10:42'),
    customer: { companyName: 'Lanka Tiles PLC', contactName: 'Dilini Perera', contactPhone: '077 214 5590', contactEmail: 'orders@lankatiles.lk' },
    pickup: { address: 'No. 215, Nawala Road', city: 'Nugegoda', contactName: null, contactPhone: null },
    pickupAt: colombo('2026-10-21', '08:00'),
    destination: { address: 'Kurunegala Distribution Yard', city: 'Kurunegala', contactName: null, contactPhone: null },
    deliverBy: colombo('2026-10-21', '15:00'),
    distanceKm: null,
    cargo: { type: 'pallets', description: 'Ceramic tiles', weightKg: 6200, unitsCount: 12, unitsDetail: '1.2 × 1.0 m', handling: 'Fragile, keep upright', note: null },
    requiredVehicleType: 'heavy-9',
    draft: null,
    quotation: null,
    tripNumber: null,
    closedAt: null,
    history: [{ type: 'submitted', title: 'Order submitted', detail: null, occurredAt: colombo('2026-10-20', '10:42'), tone: 'neutral' }],
  }

  it('starts a pending order with an empty template priced from its cargo', async () => {
    get.mockResolvedValue({ data: detail })

    const order = await getOrderDetail('ORD-1049')

    expect(order.customer).toEqual({ contact: 'Dilini Perera · 077 214 5590', email: 'orders@lankatiles.lk', customerSince: null })
    expect(order.route.destinationWhen).toBe('Same day, before 15:00')
    expect(order.cargo).toMatchObject({ weight: '6.2 t', unitsLabel: 'Pallets', units: '12 pallets · 1.2 × 1.0 m' })
    expect(order.estimate.vehicleClass).toBe('heavy-9')
    expect(order.estimate.distanceKm).toBeNull()
    expect(order.estimate.lines.map((l) => l.kind)).toEqual(['load', 'handling', 'special', 'tolls'])
    expect(order.estimate.lines.every((l) => l.amount === 0)).toBe(true)
    expect(order.estimate.savedAt).toBeNull()
  })

  it('reloads a saved draft into the form', async () => {
    get.mockResolvedValue({
      data: {
        ...detail,
        draft: {
          vehicleType: 'light-5',
          distanceKm: 96,
          lines: [{ kind: 'special', label: 'Fragile handling', detail: null, amount: 2500 }],
          validUntil: null,
          message: 'Draft only',
          savedAt: colombo('2026-10-20', '11:15'),
        },
      },
    })

    const { estimate } = await getOrderDetail('ORD-1049')

    expect(estimate).toMatchObject({ vehicleClass: 'light-5', distanceKm: 96, validUntil: '', message: 'Draft only', savedAt: '11:15' })
    expect(estimate.lines).toEqual([{ id: 'special-0', kind: 'special', label: 'Fragile handling', detail: '', amount: 2500 }])
  })
})

describe('sendQuotation', () => {
  it('sends only the priced hand lines and lets the API price the distance', async () => {
    post.mockResolvedValue({
      data: {
        orderNumber: 'ORD-1049',
        orderStatus: 'quoted',
        paymentStatus: 'awaiting-payment',
        customer: { companyName: 'Lanka Tiles PLC', contactName: 'Dilini Perera', contactPhone: null, contactEmail: 'orders@lankatiles.lk' },
        pickupCity: 'Nugegoda',
        destinationCity: 'Kurunegala',
        quotation,
      },
    })

    const sent = await sendQuotation('ORD-1049', {
      vehicleClass: 'heavy-9',
      distanceKm: 96,
      lines: [
        { id: 'load', kind: 'load', label: 'Load charge', detail: '6.2 t', amount: 4500 },
        { id: 'tolls', kind: 'tolls', label: 'Tolls and fees', detail: '', amount: 0 },
      ],
      validUntil: '2026-10-21T18:00',
      message: '  ',
    })

    const body = post.mock.calls[0][1] as { lines: { kind: string }[]; message: string | null; distanceKm: number }
    expect(body.distanceKm).toBe(96)
    expect(body.lines).toEqual([{ kind: 'load', label: 'Load charge', detail: '6.2 t', amount: 4500 }])
    expect(body.message).toBeNull()
    expect(sent).toMatchObject({ orderId: 'ORD-1049', total: 24660, contactInitials: 'DP', vehicleLabel: 'Heavy truck · up to 9 t' })
    expect(sent.response).toEqual({ status: 'awaiting', note: 'Not opened yet' })
  })
})

describe('getSentQuotation', () => {
  it('shows a declined quotation with the customer’s reason', async () => {
    get.mockResolvedValue({
      data: {
        orderNumber: 'ORD-1030',
        orderStatus: 'declined',
        paymentStatus: 'no-payment',
        customer: { companyName: 'Southern Fisheries', contactName: 'Pradeep Senanayake', contactPhone: null, contactEmail: 'x@y.lk' },
        pickupCity: 'Galle',
        destinationCity: 'Colombo',
        quotation: { ...quotation, status: 'declined', declineReason: 'Found a cheaper option', respondedAt: colombo('2026-10-12', '09:15') },
      },
    })

    const { response } = await getSentQuotation('ORD-1030')

    expect(response).toEqual({ status: 'declined', reason: 'Found a cheaper option', note: 'Declined 12 Oct, 09:15' })
  })
})
