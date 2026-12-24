import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { getAssignmentChange, getChangeCandidates, saveAssignment, toAssignmentChange } from './tripAssignmentApi'
import type { ApiTripCandidates } from './tripCreationApi'
import type { ApiTripDetail } from './tripsApi'
import { windowLabel } from './tripLabels'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn(), put: vi.fn() } }
})

const get = vi.mocked(apiClient.get)
const put = vi.mocked(apiClient.put)

/** A Colombo wall-clock time (UTC+05:30) as the API's ISO UTC. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

/** Only the fields Change assignment reads. */
function trip(overrides: Partial<ApiTripDetail> = {}): ApiTripDetail {
  return {
    tripId: 't1',
    tripNumber: 'TRP-2203',
    status: 'assigned',
    order: { orderNumber: 'ORD-1041', customerName: 'Kandy Builders' },
    route: 'Kandy → Colombo 03',
    cargo: { weightKg: 11500 },
    requiredVehicleType: 'heavy-9',
    plannedStart: colombo('2026-12-22', '08:30'),
    plannedEnd: colombo('2026-12-22', '13:00'),
    vehicle: { vehicleId: 'v1', plate: 'CP LF-2210', description: 'Ashok Leyland Ecomet', vehicleType: 'heavy-14' },
    driver: { userId: 'd1', name: 'Kasun Jayasinghe', phone: null, licenceClass: 'heavy' },
    mechanic: { userId: 'm1', name: 'Chaminda Fernando', phone: null },
    canBeChanged: true,
    ...overrides,
  } as unknown as ApiTripDetail
}

const noCandidates: ApiTripCandidates = {
  orderNumber: 'ORD-1041',
  plannedStart: colombo('2026-12-22', '08:30'),
  plannedEnd: colombo('2026-12-22', '13:00'),
  requiredVehicleType: 'heavy-9',
  cargoWeightKg: 11500,
  turnaroundMinutes: 60,
  vehicles: [],
  drivers: [],
  mechanics: [],
}

beforeEach(() => vi.clearAllMocks())

describe('toAssignmentChange', () => {
  it('keeps the current team, its names and the trip window', () => {
    const change = toAssignmentChange(trip())

    expect(change).toMatchObject({
      tripId: 'TRP-2203',
      orderId: 'ORD-1041',
      customerName: 'Kandy Builders',
      status: 'assigned',
      canChange: true,
      weightTonnes: 11.5,
      tripWindow: windowLabel(colombo('2026-12-22', '08:30'), colombo('2026-12-22', '13:00')),
      current: { vehicleId: 'v1', driverUserId: 'd1', mechanicUserId: 'm1' },
      currentNames: { vehicle: 'CP LF-2210', driver: 'Kasun Jayasinghe', mechanic: 'Chaminda Fernando' },
    })
    expect(change.vehicleTypeLabel).toContain('9')
  })

  it('has no current team for a draft', () => {
    const change = toAssignmentChange(trip({ status: 'draft', vehicle: null, driver: null, mechanic: null }))

    expect(change.current).toEqual({ vehicleId: null, driverUserId: null, mechanicUserId: null })
    expect(change.currentNames).toEqual({ vehicle: null, driver: null, mechanic: null })
  })
})

describe('getAssignmentChange', () => {
  it('loads the trip by its number', async () => {
    get.mockResolvedValue({ data: trip({ canBeChanged: false }) })

    const change = await getAssignmentChange('TRP-2203')

    expect(get).toHaveBeenCalledWith('/trips/TRP-2203')
    expect(change.canChange).toBe(false)
  })
})

describe('getChangeCandidates', () => {
  it('asks for the trip’s own window when the times are unchanged', async () => {
    get.mockResolvedValue({ data: noCandidates })

    const candidates = await getChangeCandidates('TRP-2203', null)

    expect(get).toHaveBeenCalledWith('/trips/TRP-2203/candidates', { params: undefined })
    expect(candidates.vehicles).toEqual([])
  })

  it('sends new times as the window to check', async () => {
    get.mockResolvedValue({ data: noCandidates })
    const window = { plannedStart: colombo('2026-12-23', '07:00'), plannedEnd: colombo('2026-12-23', '12:00') }

    await getChangeCandidates('TRP-2203', window)

    expect(get).toHaveBeenCalledWith('/trips/TRP-2203/candidates', { params: window })
  })
})

describe('saveAssignment', () => {
  const team = { vehicleId: 'v2', driverUserId: 'd2', mechanicUserId: 'm1' }

  it('sends the new team with a trimmed reason and no times when they are unchanged', async () => {
    put.mockResolvedValue({ data: {} })

    const saved = await saveAssignment('TRP-2203', { ...team, window: null, reason: '  Kasun is sick  ' })

    expect(saved).toBe(true)
    expect(put).toHaveBeenCalledWith('/trips/TRP-2203/assignment', {
      ...team,
      plannedStart: undefined,
      plannedEnd: undefined,
      reason: 'Kasun is sick',
    })
  })

  it('sends new times, and leaves out an empty reason (assigning a draft)', async () => {
    put.mockResolvedValue({ data: {} })
    const window = { plannedStart: colombo('2026-12-23', '07:00'), plannedEnd: colombo('2026-12-23', '12:00') }

    await saveAssignment('TRP-2203', { ...team, window, reason: '   ' })

    expect(put).toHaveBeenCalledWith('/trips/TRP-2203/assignment', { ...team, ...window, reason: undefined })
  })

  it('passes the API’s error on', async () => {
    put.mockRejectedValue(new Error('booked'))

    await expect(saveAssignment('TRP-2203', { ...team, window: null, reason: 'x' })).rejects.toThrow('booked')
  })
})
