import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import {
  type ApiTripCancellation,
  type ApiTripDetail,
  cancelTrip,
  getTripCancellation,
  getTripDetail,
  getTripsOverview,
  markTripCompleted,
} from './tripsApi'
import { weightLabel, windowLabel } from './tripLabels'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn(), post: vi.fn() } }
})

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

/** A Colombo wall-clock time (UTC+05:30) as the API's ISO UTC. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

const kasun = { userId: 'd1', name: 'Kasun Jayasinghe' }
const chaminda = { userId: 'm1', name: 'Chaminda Fernando' }
const nimal = { userId: 'c1', name: 'Nimal Perera' }

const listItem = {
  tripId: 't1',
  tripNumber: 'TRP-2203',
  orderNumber: 'ORD-1041',
  customerName: 'Kandy Builders',
  route: 'Kandy → Colombo 03',
  status: 'in-progress',
  stage: 'started',
  plannedStart: colombo('2026-10-22', '08:30'),
  plannedEnd: colombo('2026-10-22', '13:00'),
  vehicle: { vehicleId: 'v1', plate: 'CP LF-2210' },
  driver: kasun,
  mechanic: chaminda,
  startedAt: colombo('2026-10-22', '08:40'),
  startOdometerKm: 203790,
  cargoPickedUpAt: null,
  completedAt: null,
  notStartedOnTime: false,
  endOdometerMissing: false,
  completedToday: false,
}

function detail(overrides: Partial<ApiTripDetail> = {}): ApiTripDetail {
  const assignedAt = colombo('2026-10-18', '16:20')
  return {
    tripId: 't1',
    tripNumber: 'TRP-2203',
    status: 'in-progress',
    stage: 'started',
    order: {
      orderId: 'o1',
      orderNumber: 'ORD-1041',
      customerName: 'Kandy Builders',
      contactName: 'Ravindu Silva',
      contactPhone: '071 448 2210',
      contactEmail: 'ravindu@kandybuilders.lk',
      orderStatus: 'in-progress',
      paymentStatus: 'paid',
      quotedTotal: 34200,
    },
    route: 'Kandy → Colombo 03',
    pickup: { address: 'Kandy Builders yard, Peradeniya Road', city: 'Kandy', contactName: null, contactPhone: null },
    destination: { address: 'Site office, Galle Road', city: 'Colombo 03', contactName: 'Site crew', contactPhone: null },
    deliverBy: colombo('2026-10-22', '13:00'),
    cargo: { type: 'bags', description: 'Cement', weightKg: 11500, unitsCount: 230, unitsDetail: null, handling: null, note: null },
    distanceKm: 116,
    requiredVehicleType: 'heavy-9',
    plannedStart: colombo('2026-10-22', '08:30'),
    plannedEnd: colombo('2026-10-22', '13:00'),
    vehicle: { vehicleId: 'v1', plate: 'CP LF-2210', description: 'Ashok Leyland Ecomet', vehicleType: 'heavy-14' },
    driver: { userId: 'd1', name: 'Kasun Jayasinghe', phone: '077 318 5521', licenceClass: 'heavy' },
    mechanic: { userId: 'm1', name: 'Chaminda Fernando', phone: null },
    note: { text: 'Call Ravindu at the gate.', addedBy: 'Nimal Perera' },
    createdBy: nimal,
    createdAt: assignedAt,
    progress: {
      startedAt: colombo('2026-10-22', '08:40'),
      startOdometerKm: 203790,
      cargoPickedUpAt: null,
      pickupHandedOverBy: null,
      pickupCargoCondition: null,
      pickupSealNumber: null,
      deliveredAt: null,
      completedAt: null,
      endOdometerKm: null,
    },
    cancellation: null,
    markedCompleted: null,
    canBeChanged: false,
    canBeCancelled: true,
    canBeMarkedCompleted: false,
    assignments: [
      { vehicle: { vehicleId: 'v1', plate: 'CP LF-2210' }, driver: kasun, mechanic: chaminda, assignedBy: nimal, assignedAt, endedAt: null, reason: null },
    ],
    activity: [
      { type: 'started', occurredAt: colombo('2026-10-22', '08:40'), actorName: 'Kasun Jayasinghe', detail: '203790 km' },
      { type: 'assigned', occurredAt: assignedAt, actorName: 'Nimal Perera', detail: null },
      { type: 'created', occurredAt: assignedAt, actorName: 'Nimal Perera', detail: null },
    ],
    ...overrides,
  }
}

beforeEach(() => vi.clearAllMocks())

describe('labels', () => {
  it('shows weights in tonnes from 1 t and windows with one date when they stay on one day', () => {
    expect(weightLabel(11500)).toBe('11.5 t')
    expect(weightLabel(800)).toBe('800 kg')
    expect(windowLabel(colombo('2026-10-22', '07:00'), colombo('2026-10-22', '12:30'))).toBe('22 Oct, 07:00 – 12:30')
    expect(windowLabel(colombo('2026-10-22', '22:00'), colombo('2026-10-23', '03:00'))).toBe('22 Oct, 22:00 – 23 Oct, 03:00')
  })
})

describe('getTripsOverview', () => {
  it('asks for one tab and takes the counts and KPIs from the API', async () => {
    get.mockImplementation(async (url: string) =>
      url === '/trips'
        ? {
            data: {
              items: [listItem],
              page: 1,
              pageSize: 100,
              totalCount: 1,
              counts: { all: 9, draft: 1, assigned: 3, inProgress: 2, completed: 2, cancelled: 1 },
            },
          }
        : {
            data: {
              attention: [
                { kind: 'not-started', tripNumber: 'TRP-2208', title: 'TRP-2208 hasn’t started', description: 'Late', since: listItem.plannedStart },
                { kind: 'odometer-missing', tripNumber: 'TRP-2206', title: 'End odometer', description: 'Missing', since: listItem.plannedStart },
              ],
              driverUpdates: [
                { time: colombo('2026-10-22', '08:40'), driverName: 'Kasun Jayasinghe', action: 'started', tripNumber: 'TRP-2203', detail: 'Kandy → Colombo 03 · 203790 km' },
              ],
              completedToday: 4,
            },
          },
    )

    const overview = await getTripsOverview('in-progress')

    expect(get).toHaveBeenCalledWith('/trips', { params: { status: 'in-progress', pageSize: 100 } })
    expect(overview.counts).toEqual({ draft: 1, assigned: 3, 'in-progress': 2, completed: 2, cancelled: 1 })
    expect(overview.kpis).toEqual({ inProgress: 2, assigned: 3, notStartedOnTime: 1, completedToday: 4, endOdometerMissing: 1 })
    expect(overview.trips[0]).toMatchObject({
      tripId: 'TRP-2203',
      orderId: 'ORD-1041',
      vehiclePlate: 'CP LF-2210',
      driverName: 'Kasun Jayasinghe',
      mechanicName: 'Chaminda Fernando',
      scheduledAt: '22 Oct 08:30',
      startedAt: '22 Oct 08:40',
      status: 'in-progress',
    })
    expect(overview.attention[0].action).toEqual({ label: 'Open chat', to: '/coordinator/chat?trip=TRP-2208' })
    expect(overview.attention[1].action).toEqual({ label: 'View trip', to: '/coordinator/trips/TRP-2206' })
    expect(overview.driverUpdates[0]).toMatchObject({ tripId: 'TRP-2203', action: 'started', time: '22 Oct 08:40' })
  })
})

describe('getTripDetail', () => {
  it('turns the API trip into the labels the cards show', async () => {
    get.mockResolvedValue({ data: detail() })

    const trip = await getTripDetail('TRP-2203')

    expect(get).toHaveBeenCalledWith('/trips/TRP-2203')
    expect(trip).toMatchObject({
      tripId: 'TRP-2203',
      orderId: 'ORD-1041',
      pickedUpAt: null,
      pickup: { place: 'Kandy Builders yard, Peradeniya Road, Kandy', note: 'Scheduled 22 Oct, 08:30' },
      destination: { place: 'Site office, Galle Road, Colombo 03', note: 'Deliver by 22 Oct, 13:00 · Site crew' },
      cargo: 'Cement, 230 bags',
      weight: '11.5 t',
      distance: '116 km',
      tripWindow: '22 Oct, 08:30 – 13:00',
      vehicle: { plate: 'CP LF-2210', description: 'Ashok Leyland Ecomet · Heavy · 14 t' },
      driver: { name: 'Kasun Jayasinghe', initials: 'KJ', licence: 'heavy vehicle licence', phone: '077 318 5521' },
      mechanic: { name: 'Chaminda Fernando', initials: 'CF' },
      customerContact: 'Ravindu Silva · 071 448 2210',
      paymentStatus: 'paid',
      quotedFare: 34200,
      odometer: { startKm: 203790, endKm: null },
      note: { text: 'Call Ravindu at the gate.', addedBy: 'Added by Nimal Perera' },
      canCancel: true,
    })
  })

  it('marks the step the trip is waiting on, and writes the activity in words', async () => {
    get.mockResolvedValue({ data: detail() })

    const trip = await getTripDetail('TRP-2203')

    expect(trip.lifecycle.map((step) => [step.label, step.state])).toEqual([
      ['Draft', 'done'],
      ['Assigned', 'done'],
      ['In progress', 'current'],
      ['Cargo picked up', 'upcoming'],
      ['Completed', 'upcoming'],
    ])
    expect(trip.lifecycle[2].detail).toBe('Started at 203,790 km')
    expect(trip.activity.map((a) => [a.title, a.detail])).toEqual([
      ['Kasun Jayasinghe started the trip', 'Start odometer 203,790 km'],
      ['Nimal Perera assigned the trip', 'Assigned CP LF-2210, Kasun Jayasinghe and Chaminda Fernando'],
      ['Nimal Perera created the trip', 'For ORD-1041'],
    ])
  })

  it('ends a cancelled trip’s lifecycle at the cancellation', async () => {
    get.mockResolvedValue({
      data: detail({
        status: 'cancelled',
        canBeCancelled: false,
        cancellation: { cancelledAt: colombo('2026-10-22', '08:58'), cancelledBy: nimal, reason: 'Postponed.' },
      }),
    })

    const trip = await getTripDetail('TRP-2203')

    expect(trip.lifecycle.map((step) => [step.label, step.state])).toEqual([
      ['Draft', 'done'],
      ['Assigned', 'done'],
      ['In progress', 'done'],
      ['Cancelled', 'current'],
    ])
    expect(trip.lifecycle[3].detail).toBe('By Nimal Perera')
  })
})

describe('marking completed', () => {
  it('posts the reading and the trimmed reason, then shows who marked it and why', async () => {
    const completedAt = colombo('2026-10-22', '14:05')
    post.mockResolvedValue({
      data: detail({
        status: 'completed',
        stage: 'delivered',
        canBeCancelled: false,
        progress: {
          ...detail().progress,
          cargoPickedUpAt: colombo('2026-10-22', '09:10'),
          deliveredAt: colombo('2026-10-22', '12:40'),
          completedAt,
          endOdometerKm: 203906,
        },
        markedCompleted: { completedAt, markedBy: nimal, reason: 'Phone died after the delivery' },
        activity: [
          { type: 'completed', occurredAt: completedAt, actorName: 'Nimal Perera', detail: '203906 km' },
          ...detail().activity,
        ],
      }),
    })

    const trip = await markTripCompleted('TRP-2203', 203906, '  Phone died after the delivery  ')

    expect(post).toHaveBeenCalledWith('/trips/TRP-2203/mark-completed', {
      endOdometerKm: 203906,
      reason: 'Phone died after the delivery',
    })
    expect(trip.markedCompleted).toEqual({ by: 'Nimal Perera', reason: 'Phone died after the delivery' })
    expect(trip.lifecycle.at(-1)).toMatchObject({ label: 'Completed', detail: 'Marked by Nimal Perera · End odometer 203,906 km', state: 'done' })
    expect(trip.activity[0]).toMatchObject({
      title: 'Nimal Perera marked the trip completed',
      detail: 'End odometer 203,906 km · Reason: Phone died after the delivery',
    })
  })

  it('passes on whether the trip can be marked completed', async () => {
    get.mockResolvedValue({ data: detail({ stage: 'delivered', canBeMarkedCompleted: true }) })

    expect((await getTripDetail('TRP-2203')).canMarkCompleted).toBe(true)
  })
})

describe('cancelling', () => {
  it('posts the trimmed reason and shows what the API returned', async () => {
    const response: ApiTripCancellation = {
      tripId: 't1',
      tripNumber: 'TRP-2203',
      orderNumber: 'ORD-1041',
      customerName: 'Kandy Builders',
      statusWhenCancelled: 'in-progress',
      stageWhenCancelled: 'started',
      cancelledAt: colombo('2026-10-22', '08:58'),
      cancelledBy: nimal,
      reason: 'Postponed.',
      vehiclePlate: 'CP LF-2210',
      driverName: 'Kasun Jayasinghe',
      mechanicName: 'Chaminda Fernando',
      startOdometerKm: 203790,
      awaitsRefund: true,
      refundAmount: 34200,
      notified: [
        { userId: 'd1', name: 'Kasun Jayasinghe', role: 'driver' },
        { userId: 'u9', name: 'Kandy Builders', role: 'customer' },
      ],
    }
    post.mockResolvedValue({ data: response })

    const cancellation = await cancelTrip('TRP-2203', '  Postponed.  ')

    expect(post).toHaveBeenCalledWith('/trips/TRP-2203/cancel', { reason: 'Postponed.' })
    expect(cancellation).toMatchObject({
      statusWhenCancelled: 'In progress, before pickup',
      cancelledBy: 'Nimal Perera · 22 Oct, 08:58',
      refund: 34200,
      driverPreview: { title: 'Trip cancelled · TRP-2203' },
    })
    expect(cancellation.notifications.map((n) => [n.name, n.role, n.sentTo, n.status])).toEqual([
      ['Kasun Jayasinghe', 'Driver', 'Driver app', 'sent'],
      ['Kandy Builders', 'Customer', 'In-app and email', 'sent'],
    ])
  })

  it('rebuilds the Trip cancelled page from the trip, so it survives a reload', async () => {
    get.mockResolvedValue({
      data: detail({
        status: 'cancelled',
        progress: { ...detail().progress, startedAt: null, startOdometerKm: null },
        cancellation: { cancelledAt: colombo('2026-10-22', '07:30'), cancelledBy: nimal, reason: 'Customer postponed.' },
      }),
    })

    const cancellation = await getTripCancellation('TRP-2203')

    expect(cancellation).toMatchObject({
      statusWhenCancelled: 'Assigned',
      reason: 'Customer postponed.',
      vehiclePlate: 'CP LF-2210',
      refund: 34200,
    })
    expect(cancellation.notifications.map((n) => n.name)).toEqual(['Kasun Jayasinghe', 'Chaminda Fernando', 'Kandy Builders'])
  })

  it('is "not found" for a trip that wasn’t cancelled', async () => {
    get.mockResolvedValue({ data: detail() })

    await expect(getTripCancellation('TRP-2203')).rejects.toMatchObject({ status: 404 })
  })
})
