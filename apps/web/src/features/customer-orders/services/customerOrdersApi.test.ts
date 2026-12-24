import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { emptyDraft } from '../newOrderOptions'
import {
  acceptQuotation,
  createOrder,
  declineQuotation,
  getMyOrders,
  getMyQuotations,
  getOrderDetail,
  getQuotation,
  MY_ORDERS_PAGE_SIZE,
  QUOTATIONS_PAGE_SIZE,
} from './customerOrdersApi'
import type { ApiCustomerQuotation } from './quotationMapping'

vi.mock('@/services/apiClient', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/services/apiClient')>()),
  apiClient: { get: vi.fn(), post: vi.fn() },
}))

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

beforeEach(() => {
  vi.clearAllMocks()
})

describe('getMyOrders', () => {
  it('asks the API for one page of the tab and maps the rows', async () => {
    get.mockResolvedValue({
      data: {
        items: [
          {
            orderNumber: 'ORD-1100',
            createdAt: colombo('2026-10-17', '10:42'),
            pickupCity: 'Colombo 15',
            destinationCity: 'Matara',
            pickupAt: colombo('2026-10-23', '08:00'),
            cargoType: 'Ceramic tiles',
            packing: 'pallets',
            weightKg: 8000,
            unitsCount: 16,
            status: 'pending-review',
            paymentStatus: 'not-due',
            amount: null,
          },
        ],
        page: 1,
        pageSize: MY_ORDERS_PAGE_SIZE,
        totalCount: 1,
        tabCounts: { all: 1, 'pending-review': 1, quoted: 0, 'in-progress': 0, completed: 0, declined: 0 },
      },
    })

    const result = await getMyOrders({ tab: 'pending-review', search: '  matara ', period: 'last-3-months', page: 1 })

    expect(get).toHaveBeenCalledWith('/customer/orders', {
      params: { tab: 'pending-review', search: 'matara', period: 'last-3-months', page: 1, pageSize: 7 },
    })
    expect(result.items[0]).toMatchObject({ orderId: 'ORD-1100', route: 'Colombo 15 → Matara', cargo: 'Ceramic tiles · 8 t' })
    expect(result).toMatchObject({ total: 1, pageCount: 1 })
  })

  it('leaves out an empty search', async () => {
    get.mockResolvedValue({ data: { items: [], page: 1, pageSize: 7, totalCount: 0, tabCounts: {} } })

    await getMyOrders({ tab: 'all', search: ' ', period: 'all-time', page: 1 })

    expect(get.mock.calls[0][1]).toMatchObject({ params: { search: undefined } })
  })
})

describe('getOrderDetail', () => {
  it('reads one order by its number', async () => {
    get.mockResolvedValue({
      data: {
        orderNumber: 'ORD-1100',
        status: 'pending-review',
        paymentStatus: 'not-due',
        createdAt: colombo('2026-10-15', '10:05'),
        customer: { companyName: 'Lanka Tiles PLC', contactName: 'Dilini Perera', contactPhone: '077 214 5590', contactEmail: 'd@lt.lk' },
        pickup: { address: 'No. 82', city: 'Colombo 15', contactName: 'Dilini Perera', contactPhone: '077 214 5590' },
        pickupAt: colombo('2026-10-21', '08:00'),
        destination: { address: 'Showroom', city: 'Galle', contactName: 'Nadeesha', contactPhone: '091 222 4410' },
        deliverBy: null,
        cargo: { cargoType: 'Ceramic tiles', packing: 'cartons', description: 'Tiles', weightKg: 500, unitsCount: 20, unitsDetail: null, handling: [], note: null },
        amount: null,
        quotation: null,
        tripNumber: null,
        closedAt: null,
        history: [],
      },
    })

    const order = await getOrderDetail('ORD-1100')

    expect(get).toHaveBeenCalledWith('/customer/orders/ORD-1100')
    expect(order).toMatchObject({ orderId: 'ORD-1100', route: 'Colombo 15 → Galle', cargoSummary: '500 kg ceramic tiles' })
    expect(order.cargo.unitsLabel).toBe('Cartons')
  })

  it('passes an API 404 through for the "Order not found" state', async () => {
    const { ApiError } = await import('@/services/apiClient')
    get.mockRejectedValue(new ApiError('Order ORD-9999 was not found.', 404, { errorCode: 'orders.not_found' }))

    await expect(getOrderDetail('ORD-9999')).rejects.toMatchObject({ status: 404, errorCode: 'orders.not_found' })
  })
})

describe('createOrder', () => {
  it('posts the mapped request and returns the new order number', async () => {
    post.mockResolvedValue({ data: { orderNumber: 'ORD-1101', status: 'pending-review', createdAt: '2026-12-17T04:00:00Z' } })
    const draft = {
      ...emptyDraft,
      pickup: { ...emptyDraft.pickup, address: 'No. 82', city: 'Colombo 15', date: '2026-12-20', time: '08:00', contactName: 'Dilini', contactPhone: '0772145590' },
      cargo: { ...emptyDraft.cargo, cargoType: 'Cement', packing: 'bags' as const, weightKg: '2,500', quantity: '50' },
    }

    const created = await createOrder(draft)

    expect(created).toEqual({ orderId: 'ORD-1101' })
    const [url, body] = post.mock.calls[0]
    expect(url).toBe('/customer/orders')
    expect(body).toMatchObject({
      pickupAt: '2026-12-20T02:30:00.000Z',
      deliverBy: null,
      cargo: { cargoType: 'Cement', packing: 'bags', weightKg: 2500, unitsCount: 50 },
    })
  })
})

/* ───────────── Quotations ───────────── */

/** The parts of an API quotation the service tests look at; the mapping tests cover the rest. */
const apiQuotation = (overrides: Partial<ApiCustomerQuotation> = {}): ApiCustomerQuotation => ({
  orderNumber: 'ORD-1049',
  quotationNumber: 'QT-2026-0012',
  status: 'sent',
  vehicleType: 'heavy-9',
  lines: [{ kind: 'distance', label: 'Distance charge', detail: '96 km × LKR 210', amount: 20160 }],
  total: 20160,
  validUntil: colombo('2026-10-21', '18:00'),
  messageToCustomer: null,
  sentAt: colombo('2026-10-20', '11:20'),
  sentBy: { name: 'Nimal Perera', role: 'Operational Coordinator' },
  respondedAt: null,
  declineReason: null,
  orderStatus: 'quoted',
  paymentStatus: 'awaiting-payment',
  order: {
    pickup: { address: 'No. 215, Nawala Road', city: 'Nugegoda', contactName: null, contactPhone: null },
    pickupAt: colombo('2026-10-23', '08:00'),
    destination: { address: 'Distribution Yard', city: 'Kurunegala', contactName: null, contactPhone: null },
    deliverBy: null,
    cargo: {
      cargoType: 'Ceramic tiles',
      packing: 'pallets',
      description: 'Floor tiles',
      weightKg: 6200,
      unitsCount: 12,
      unitsDetail: null,
      handling: [],
      note: null,
    },
  },
  ...overrides,
})

describe('getMyQuotations', () => {
  it('asks for one page of the tab and maps the result', async () => {
    get.mockResolvedValue({
      data: {
        items: [],
        page: 1,
        pageSize: QUOTATIONS_PAGE_SIZE,
        totalCount: 0,
        tabCounts: { awaiting: 0, accepted: 0, declined: 0, expired: 0, all: 0 },
        soonestAwaiting: null,
      },
    })

    const result = await getMyQuotations({ tab: 'accepted', page: 2 })

    expect(get).toHaveBeenCalledWith('/customer/quotations', { params: { tab: 'accepted', page: 2, pageSize: QUOTATIONS_PAGE_SIZE } })
    expect(result).toMatchObject({ items: [], pageCount: 1, soonestAwaiting: null })
  })
})

describe('getQuotation', () => {
  it('reads the order’s quotation', async () => {
    get.mockResolvedValue({ data: apiQuotation() })

    const quotation = await getQuotation('ORD-1049')

    expect(get).toHaveBeenCalledWith('/customer/orders/ORD-1049/quotation')
    expect(quotation).toMatchObject({ orderId: 'ORD-1049', status: 'awaiting', total: 20160 })
  })
})

describe('acceptQuotation / declineQuotation', () => {
  it('accepts and returns the accepted quotation', async () => {
    post.mockResolvedValue({ data: apiQuotation({ status: 'accepted', orderStatus: 'accepted' }) })

    const quotation = await acceptQuotation('ORD-1049')

    expect(post).toHaveBeenCalledWith('/customer/orders/ORD-1049/quotation/accept')
    expect(quotation).toMatchObject({ status: 'accepted', paymentDue: true })
  })

  it('declines with the reason', async () => {
    post.mockResolvedValue({ data: apiQuotation({ status: 'declined', orderStatus: 'declined', declineReason: 'Too high' }) })

    const quotation = await declineQuotation('ORD-1049', 'Too high')

    expect(post).toHaveBeenCalledWith('/customer/orders/ORD-1049/quotation/decline', { reason: 'Too high' })
    expect(quotation).toMatchObject({ status: 'declined', declineReason: 'Too high' })
  })

  it('rewords a 409 and keeps its status and code', async () => {
    const { ApiError } = await import('@/services/apiClient')
    post.mockRejectedValue(new ApiError('Expired.', 409, { errorCode: 'orders.quotation_expired' }))

    await expect(acceptQuotation('ORD-1049')).rejects.toMatchObject({
      status: 409,
      errorCode: 'orders.quotation_expired',
      message: expect.stringMatching(/^This quotation has expired/),
    })
  })

  it('keeps the 400 field error for the reason', async () => {
    const { ApiError } = await import('@/services/apiClient')
    post.mockRejectedValue(
      new ApiError('Validation failed.', 400, { errorCode: 'validation_failed', errors: { reason: ['Tell the coordinator why you are declining.'] } }),
    )

    const error = await declineQuotation('ORD-1049', ' ').catch((caught: unknown) => caught)

    expect(error).toMatchObject({ status: 400 })
    expect((error as InstanceType<typeof ApiError>).fieldError('reason')).toBe('Tell the coordinator why you are declining.')
  })
})
