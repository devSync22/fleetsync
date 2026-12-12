import { ApiError } from '@/services/apiClient'
import { readyOrdersMock, tripCandidatesMock, trp2207Creation } from '../mocks/createTripMock'
import type { CreateTripInput, ReadyOrder, TripCandidates, TripCreation } from '../types'

/*
 * Create trip, still mocked: slice 5b moves it onto GET /api/trips/ready-orders, GET /api/trips/candidates and
 * POST /api/trips. Trips created here exist only in this browser session, so they don't appear in the Trips list,
 * which is already on the API.
 * In dev, add `mock=error` to the URL query to preview the error states and `mock=empty` for an empty order list.
 */

const MOCK_LATENCY_MS = 400
const COORDINATOR_NAME = 'Nimal Perera'

let nextTripNumber = 2215
const usedOrders = new Set<string>()
const creations = new Map<string, TripCreation>([['TRP-2207', trp2207Creation]])

async function mockRequest(): Promise<string | null> {
  await new Promise((resolve) => setTimeout(resolve, MOCK_LATENCY_MS))
  const scenario = import.meta.env.DEV ? new URLSearchParams(window.location.search).get('mock') : null
  if (scenario === 'error') {
    throw new ApiError('Check your connection and try again. If it keeps happening, contact support.')
  }
  return scenario
}

function nowTime() {
  return new Date().toTimeString().slice(0, 5)
}

/** Paid orders that don't have a trip yet ("Ready for a trip"); orders used in this session drop off. */
export async function getReadyOrders(): Promise<ReadyOrder[]> {
  const scenario = await mockRequest()
  if (scenario === 'empty') return []
  return readyOrdersMock.filter((order) => !usedOrders.has(order.orderId))
}

/** Vehicles, drivers and mechanics free for the whole trip window of the order. */
export async function getTripCandidates(): Promise<TripCandidates> {
  await mockRequest()
  return { ...tripCandidatesMock, nextTripId: `TRP-${nextTripNumber}` }
}

export async function createTrip(input: CreateTripInput): Promise<{ tripId: string }> {
  const [orders, candidates] = await Promise.all([getReadyOrders(), getTripCandidates()])
  const order = orders.find((o) => o.orderId === input.orderId)
  const vehicle = candidates.vehicles.find((v) => v.plate === input.vehiclePlate)
  const driver = candidates.drivers.find((d) => d.code === input.driverCode)
  const mechanic = candidates.mechanics.find((m) => m.code === input.mechanicCode)
  if (!order || !vehicle || !driver || !mechanic) {
    throw new ApiError('That order, vehicle or person is no longer available. Refresh and try again.', 409)
  }

  const tripId = `TRP-${nextTripNumber++}`
  const time = nowTime()
  usedOrders.add(order.orderId)
  creations.set(tripId, {
    tripId,
    orderId: order.orderId,
    customerName: order.customerName,
    route: order.route,
    startLabel: order.pickupLabel.replace(', ', ' at '),
    tripWindow: order.tripWindow.replace(' · ', ', '),
    cargo: order.cargoLabel,
    vehiclePlate: vehicle.plate,
    driverName: driver.name,
    mechanicName: mechanic.name,
    createdBy: `${COORDINATOR_NAME} · ${time}`,
    notifications: [
      { name: driver.name, initials: driver.initials, role: `Driver · ${driver.code}`, sentTo: 'Driver app', sentAt: time, status: 'not-opened' },
      { name: mechanic.name, initials: mechanic.initials, role: `Mechanic · ${mechanic.code}`, sentTo: 'Mechanic app', sentAt: time, status: 'not-opened' },
    ],
    driverPreview: {
      title: `New trip assigned · ${tripId}`,
      body: `${order.route} · ${order.pickupLabel} · Vehicle ${vehicle.plate}. Tap to view the trip.`,
    },
  })
  return { tripId }
}

export async function getTripCreation(tripId: string): Promise<TripCreation> {
  await mockRequest()
  const creation = creations.get(tripId)
  if (!creation) throw new ApiError(`No new trip ${tripId} was found.`, 404)
  return creation
}
