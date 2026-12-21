import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { emptyDraft } from '../newOrderOptions'
import { createOrder, getMyOrders, getOrderDetail, MY_ORDERS_PAGE_SIZE } from './customerOrdersApi'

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
