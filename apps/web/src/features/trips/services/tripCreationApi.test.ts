import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import {
  type ApiReadyOrder,
  type ApiTripCandidates,
  createTrip,
  getReadyOrders,
  getTripCandidates,
  toTripCreation,
} from './tripCreationApi'
import type { ApiTripDetail } from './tripsApi'
import { canDrive } from './tripLabels'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn(), post: vi.fn() } }
})

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

/** A Colombo wall-clock time (UTC+05:30) as the API's ISO UTC. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const readyOrder: ApiReadyOrder = {
  orderId: 'o1',
  orderNumber: 'ORD-1044',
  customerName: 'Kandy Builders',
  pickup: { address: '12 Peradeniya Rd', city: 'Kandy', contactName: null, contactPhone: null },
  destination: { address: '45 Galle Rd', city: 'Colombo 03', contactName: 'Ruwan', contactPhone: null },
  pickupAt: colombo('2026-12-20', '07:00'),
  deliverBy: colombo('2026-12-20', '12:30'),
  plannedStart: colombo('2026-12-20', '07:00'),
  plannedEnd: colombo('2026-12-20', '12:30'),
  cargo: { type: 'pallets', description: 'Cement', weightKg: 8500, unitsCount: 12 },
  distanceKm: 116,
  vehicleType: 'heavy-9',
  quotedTotal: 85000,
}

const candidates: ApiTripCandidates = {
  orderNumber: 'ORD-1044',
  plannedStart: readyOrder.plannedStart,
  plannedEnd: readyOrder.plannedEnd,
  requiredVehicleType: 'heavy-9',
  cargoWeightKg: 8500,
  turnaroundMinutes: 60,
  vehicles: [
    {
      vehicleId: 'v1', plate: 'WP CAB-4521', description: 'Isuzu Forward', vehicleType: 'heavy-9', capacityTonnes: 9,
      homeBase: 'Kandy', status: 'available', currentOdometerKm: 187400, available: true, reasons: [], conflictingTrips: [],
    },
    {
      vehicleId: 'v2', plate: 'CP LF-2210', description: 'Tata 1613', vehicleType: 'heavy-9', capacityTonnes: 9,
      homeBase: 'Colombo', status: 'available', currentOdometerKm: 90210, available: false, reasons: ['booked'],
      conflictingTrips: ['TRP-2301'],
    },
    {
      vehicleId: 'v3', plate: 'WP LB-1180', description: 'Canter', vehicleType: 'light-5', capacityTonnes: 5,
      homeBase: 'Colombo', status: 'under-maintenance', currentOdometerKm: 40000, available: false,
      reasons: ['under-maintenance', 'vehicle-type-too-small'], conflictingTrips: [],
    },
  ],
  drivers: [
    {
      userId: 'd1', name: 'Kasun Jayasinghe', phone: '077 123 4567', licenceClass: 'heavy', licenceExpiry: '2028-01-01',
      lastTripEndedAt: null, tripsThisWeek: 2, available: true, reasons: [], conflictingTrips: [],
    },
    {
      userId: 'd2', name: 'Saman Silva', phone: null, licenceClass: 'light-lorry', licenceExpiry: '2028-01-01',
      lastTripEndedAt: null, tripsThisWeek: 0, available: false, reasons: ['licence-class'], conflictingTrips: [],
    },
  ],
  mechanics: [
    {
      userId: 'm1', name: 'Chaminda Fernando', phone: null, overlappingTrips: 3, maxTrips: 3, available: false,
      reasons: ['fully-booked'], conflictingTrips: ['TRP-2301', 'TRP-2302', 'TRP-2303'],
    },
  ],
}

beforeEach(() => {
  get.mockReset()
  post.mockReset()
})

describe('getReadyOrders', () => {
  it('maps the order to the labels the dialog and strip show', async () => {
    get.mockResolvedValueOnce({ data: [readyOrder] })

    const [order] = await getReadyOrders()

    expect(get).toHaveBeenCalledWith('/trips/ready-orders')
    expect(order).toMatchObject({
      orderId: 'ORD-1044',
      route: 'Kandy → Colombo 03',
      origin: 'Kandy',
      pickupLabel: '20 Dec, 07:00',
      cargoLabel: 'Cement · 12 pallets · 8.5 t',
      weightTonnes: 8.5,
      tripWindow: '20 Dec, 07:00 – 12:30',
      tripHours: '07:00 – 12:30',
      distanceKm: 116,
      vehicleTypeLabel: 'Heavy · 9 t',
    })
  })
})

describe('getTripCandidates', () => {
  it('asks for the order and turns the reasons into a status and words', async () => {
    get.mockResolvedValueOnce({ data: candidates })

    const result = await getTripCandidates('ORD-1044')

    expect(get).toHaveBeenCalledWith('/trips/candidates', { params: { orderNumber: 'ORD-1044' } })
    expect(result.vehicles.map((v) => [v.plate, v.status, v.reason])).toEqual([
      ['WP CAB-4521', 'available', null],
      ['CP LF-2210', 'busy', 'On TRP-2301'],
      ['WP LB-1180', 'in-maintenance', 'In maintenance'],
    ])
    expect(result.drivers[0]).toMatchObject({ id: 'd1', licence: 'Heavy', lastTripEnded: 'No trips yet', available: true })
    expect(result.drivers[1]).toMatchObject({ status: 'not-suitable', reason: "Licence doesn't cover Heavy · 9 t" })
    expect(result.mechanics[0]).toMatchObject({
      initials: 'CF',
      status: 'busy',
      reason: 'Already on TRP-2301, TRP-2302, TRP-2303',
    })
  })
})

describe('createTrip', () => {
  it('posts the order number and the chosen ids, and returns the trip number', async () => {
    post.mockResolvedValueOnce({ data: { tripId: 'guid', tripNumber: 'TRP-2306' } })

    const result = await createTrip({ orderId: 'ORD-1044', vehicleId: 'v1', driverUserId: 'd1', mechanicUserId: 'm1' })

    expect(post).toHaveBeenCalledWith('/trips', {
      orderNumber: 'ORD-1044',
      vehicleId: 'v1',
      driverUserId: 'd1',
      mechanicUserId: 'm1',
    })
    expect(result).toEqual({ tripId: 'TRP-2306' })
  })
})

describe('toTripCreation', () => {
  it('lists the driver, mechanic and customer as notified and previews the driver alert', () => {
    const trip = {
      tripNumber: 'TRP-2306',
      status: 'assigned',
      order: { orderNumber: 'ORD-1044', customerName: 'Kandy Builders' },
      route: 'Kandy → Colombo 03',
      plannedStart: readyOrder.plannedStart,
      plannedEnd: readyOrder.plannedEnd,
      cargo: { type: 'pallets', description: 'Cement', weightKg: 8500, unitsCount: 12 },
      vehicle: { vehicleId: 'v1', plate: 'WP CAB-4521', description: 'Isuzu Forward', vehicleType: 'heavy-9' },
      driver: { userId: 'd1', name: 'Kasun Jayasinghe', phone: null, licenceClass: 'heavy' },
      mechanic: { userId: 'm1', name: 'Chaminda Fernando', phone: null },
      createdBy: { userId: 'c1', name: 'Nimal Perera' },
      createdAt: colombo('2026-12-15', '10:42'),
      assignments: [
        {
          vehicle: { vehicleId: 'v1', plate: 'WP CAB-4521' },
          driver: { userId: 'd1', name: 'Kasun Jayasinghe' },
          mechanic: { userId: 'm1', name: 'Chaminda Fernando' },
          assignedBy: { userId: 'c1', name: 'Nimal Perera' },
          assignedAt: colombo('2026-12-15', '10:42'),
          endedAt: null,
          reason: null,
        },
      ],
    } as unknown as ApiTripDetail

    const creation = toTripCreation(trip)

    expect(creation).toMatchObject({
      tripId: 'TRP-2306',
      startLabel: '20 Dec at 07:00',
      tripWindow: '20 Dec, 07:00 – 12:30',
      cargo: 'Cement · 12 pallets · 8.5 t',
      vehiclePlate: 'WP CAB-4521',
    })
    expect(creation.notifications.map((n) => [n.name, n.role, n.sentAt, n.status])).toEqual([
      ['Kasun Jayasinghe', 'Driver', '10:42', 'sent'],
      ['Chaminda Fernando', 'Mechanic', '10:42', 'sent'],
      ['Kandy Builders', 'Customer', '10:42', 'sent'],
    ])
    expect(creation.driverPreview).toEqual({
      title: 'New trip assigned · TRP-2306',
      body: 'Kandy → Colombo 03 · 20 Dec, 07:00 · Vehicle WP CAB-4521. Open the trip for the details.',
    })
  })
})

describe('canDrive', () => {
  it('matches the API licence rules', () => {
    expect(canDrive('light-lorry', 'light-5')).toBe(true)
    expect(canDrive('light-lorry', 'heavy-9')).toBe(false)
    expect(canDrive('light', 'light-5')).toBe(false)
    expect(canDrive('heavy-trailer', 'heavy-14')).toBe(true)
  })
})
