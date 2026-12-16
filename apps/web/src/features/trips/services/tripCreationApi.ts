import { apiClient } from '@/services/apiClient'
import { dayTime, localDay, shortDateTime, timeOf } from '@/lib/localTime'
import {
  type ApiCargoType,
  type ApiLicenceClass,
  type ApiVehicleType,
  cargoNouns,
  initialsOf,
  vehicleTypeLabels,
  weightLabel,
  windowLabel,
} from './tripLabels'
import { type ApiTripDetail, getApiTrip } from './tripsApi'
import type {
  CandidateStatus,
  CreateTripInput,
  DriverCandidate,
  MechanicCandidate,
  ReadyOrder,
  SentNotification,
  TripCandidates,
  TripCreation,
  VehicleCandidate,
} from '../types'

/*
 * Create trip, backed by the Trips module (docs/design/trips-availability-plan.md §7):
 * GET /api/trips/ready-orders, GET /api/trips/candidates and POST /api/trips. The Trip created page reads the new
 * trip back from GET /api/trips/{tripNumber}, so it survives a reload.
 */

// ---- What the API sends ------------------------------------------------------

interface ApiStop {
  address: string
  city: string
  contactName: string | null
  contactPhone: string | null
}

interface ApiCargo {
  type: ApiCargoType
  description: string
  weightKg: number
  unitsCount: number
}

export interface ApiReadyOrder {
  orderId: string
  orderNumber: string
  customerName: string
  pickup: ApiStop
  destination: ApiStop
  pickupAt: string
  deliverBy: string | null
  plannedStart: string
  plannedEnd: string
  cargo: ApiCargo
  distanceKm: number | null
  vehicleType: ApiVehicleType
  quotedTotal: number
}

type ApiVehicleStatus = 'available' | 'under-maintenance' | 'out-of-service' | 'retired'

interface ApiCandidate {
  available: boolean
  reasons: string[]
  conflictingTrips: string[]
}

export interface ApiVehicleCandidate extends ApiCandidate {
  vehicleId: string
  plate: string
  description: string
  vehicleType: ApiVehicleType
  capacityTonnes: number
  homeBase: string
  status: ApiVehicleStatus
  currentOdometerKm: number
}

export interface ApiDriverCandidate extends ApiCandidate {
  userId: string
  name: string
  phone: string | null
  licenceClass: ApiLicenceClass
  licenceExpiry: string | null
  lastTripEndedAt: string | null
  tripsThisWeek: number
}

export interface ApiMechanicCandidate extends ApiCandidate {
  userId: string
  name: string
  phone: string | null
  overlappingTrips: number
  maxTrips: number
}

export interface ApiTripCandidates {
  orderNumber: string
  plannedStart: string
  plannedEnd: string
  requiredVehicleType: ApiVehicleType
  cargoWeightKg: number
  turnaroundMinutes: number
  vehicles: ApiVehicleCandidate[]
  drivers: ApiDriverCandidate[]
  mechanics: ApiMechanicCandidate[]
}

interface ApiCreatedTrip {
  tripId: string
  tripNumber: string
}

// ---- Ready orders ------------------------------------------------------------

/** "07:00 – 12:30", or the whole window when it crosses midnight. */
function hoursLabel(start: string, end: string): string {
  return localDay(start) === localDay(end) ? `${timeOf(start)} – ${timeOf(end)}` : windowLabel(start, end)
}

export function toReadyOrder(order: ApiReadyOrder): ReadyOrder {
  const { cargo } = order
  return {
    orderId: order.orderNumber,
    customerName: order.customerName,
    route: `${order.pickup.city} → ${order.destination.city}`,
    origin: order.pickup.city,
    pickupLabel: shortDateTime(order.pickupAt),
    cargoLabel: [cargo.description, `${cargo.unitsCount} ${cargoNouns[cargo.type] ?? 'units'}`, weightLabel(cargo.weightKg)].join(' · '),
    weightTonnes: cargo.weightKg / 1000,
    tripWindow: windowLabel(order.plannedStart, order.plannedEnd),
    tripHours: hoursLabel(order.plannedStart, order.plannedEnd),
    distanceKm: order.distanceKm,
    vehicleType: order.vehicleType,
    vehicleTypeLabel: vehicleTypeLabels[order.vehicleType] ?? order.vehicleType,
  }
}

/** Accepted, paid orders without a trip, earliest pickup first. */
export async function getReadyOrders(): Promise<ReadyOrder[]> {
  const { data } = await apiClient.get<ApiReadyOrder[]>('/trips/ready-orders')
  return data.map(toReadyOrder)
}

// ---- Candidates --------------------------------------------------------------

const shortLicence: Record<ApiLicenceClass, string> = {
  light: 'Light',
  'light-lorry': 'Light lorry',
  heavy: 'Heavy',
  'heavy-trailer': 'Heavy trailer',
}

function statusOf(reasons: string[]): CandidateStatus {
  const first = reasons[0]
  if (first === undefined) return 'available'
  if (first === 'booked' || first === 'fully-booked') return 'busy'
  if (first === 'under-maintenance') return 'in-maintenance'
  if (first === 'out-of-service' || first === 'retired' || first === 'account-inactive') return 'inactive'
  return 'not-suitable'
}

/** The first reason in words, e.g. "On TRP-2301" or "Licence expired". */
function reasonOf(candidate: ApiCandidate, context: ApiTripCandidates): string | null {
  if (candidate.available) return null
  const trips = candidate.conflictingTrips
  const reason = candidate.reasons[0]
  switch (reason) {
    case 'booked':
      return trips.length ? `On ${trips.join(', ')}` : 'Booked in this window'
    case 'fully-booked':
      return trips.length ? `Already on ${trips.join(', ')}` : 'Fully booked in this window'
    case 'under-maintenance':
      return 'In maintenance'
    case 'out-of-service':
      return 'Out of service'
    case 'retired':
      return 'Retired'
    case 'vehicle-type-too-small':
      return `Too small: the order needs ${vehicleTypeLabels[context.requiredVehicleType] ?? context.requiredVehicleType}`
    case 'over-capacity':
      return `Can't carry ${weightLabel(context.cargoWeightKg)}`
    case 'account-inactive':
      return 'Account inactive'
    case 'licence-class':
      return `Licence doesn't cover ${vehicleTypeLabels[context.requiredVehicleType] ?? 'this vehicle'}`
    case 'licence-expired':
      return 'Licence expired'
    case 'licence-expiry-unknown':
      return 'Licence expiry not recorded'
    default:
      return 'Not available'
  }
}

function availabilityOf(candidate: ApiCandidate, context: ApiTripCandidates) {
  return {
    available: candidate.available,
    status: candidate.available ? ('available' as const) : statusOf(candidate.reasons),
    reason: reasonOf(candidate, context),
  }
}

export function toTripCandidates(data: ApiTripCandidates): TripCandidates {
  const vehicles: VehicleCandidate[] = data.vehicles.map((v) => ({
    id: v.vehicleId,
    plate: v.plate,
    model: v.description,
    vehicleType: v.vehicleType,
    capacityTonnes: v.capacityTonnes,
    homeBase: v.homeBase,
    odometerKm: v.currentOdometerKm,
    ...availabilityOf(v, data),
  }))
  const drivers: DriverCandidate[] = data.drivers.map((d) => ({
    id: d.userId,
    name: d.name,
    initials: initialsOf(d.name),
    phone: d.phone,
    licenceClass: d.licenceClass,
    licence: shortLicence[d.licenceClass] ?? d.licenceClass,
    lastTripEnded: d.lastTripEndedAt ? dayTime(d.lastTripEndedAt) : 'No trips yet',
    tripsThisWeek: d.tripsThisWeek,
    ...availabilityOf(d, data),
  }))
  const mechanics: MechanicCandidate[] = data.mechanics.map((m) => ({
    id: m.userId,
    name: m.name,
    initials: initialsOf(m.name),
    phone: m.phone,
    overlappingTrips: m.overlappingTrips,
    maxTrips: m.maxTrips,
    ...availabilityOf(m, data),
  }))
  return { vehicles, drivers, mechanics }
}

/** Every vehicle, active driver and active mechanic for the order's trip window, with why the busy ones can't go. */
export async function getTripCandidates(orderNumber: string): Promise<TripCandidates> {
  const { data } = await apiClient.get<ApiTripCandidates>('/trips/candidates', { params: { orderNumber } })
  return toTripCandidates(data)
}

// ---- Create ------------------------------------------------------------------

/** Creates an assigned trip in the order's window; the API re-checks every choice and answers 409 on a clash. */
export async function createTrip(input: CreateTripInput): Promise<{ tripId: string }> {
  const { data } = await apiClient.post<ApiCreatedTrip>('/trips', {
    orderNumber: input.orderId,
    vehicleId: input.vehicleId,
    driverUserId: input.driverUserId,
    mechanicUserId: input.mechanicUserId,
  })
  return { tripId: data.tripNumber }
}

// ---- Trip created ------------------------------------------------------------

/**
 * The Trip created page, rebuilt from the trip's details. The people told are the ones the API notifies on
 * assignment: the driver, the mechanic and the customer.
 */
export function toTripCreation(trip: ApiTripDetail): TripCreation {
  const assignment = trip.assignments.at(-1) ?? null
  const sentAt = timeOf(assignment?.assignedAt ?? trip.createdAt)
  const vehiclePlate = trip.vehicle?.plate ?? assignment?.vehicle.plate ?? '—'
  const driverName = trip.driver?.name ?? assignment?.driver.name ?? null
  const mechanicName = trip.mechanic?.name ?? assignment?.mechanic.name ?? null
  const notify = (name: string, role: string, sentTo: string): SentNotification => ({
    name,
    initials: initialsOf(name),
    role,
    sentTo,
    sentAt,
    // Read status isn't tracked for trip notifications yet, so the page says they were sent.
    status: 'sent',
  })
  const { cargo } = trip

  return {
    tripId: trip.tripNumber,
    orderId: trip.order.orderNumber,
    customerName: trip.order.customerName,
    route: trip.route,
    startLabel: shortDateTime(trip.plannedStart).replace(', ', ' at '),
    tripWindow: windowLabel(trip.plannedStart, trip.plannedEnd),
    cargo: [cargo.description, `${cargo.unitsCount} ${cargoNouns[cargo.type] ?? 'units'}`, weightLabel(cargo.weightKg)].join(' · '),
    vehiclePlate,
    driverName: driverName ?? '—',
    mechanicName: mechanicName ?? '—',
    createdBy: `${trip.createdBy.name} · ${dayTime(trip.createdAt)}`,
    notifications: [
      ...(driverName ? [notify(driverName, 'Driver', 'Driver app')] : []),
      ...(mechanicName ? [notify(mechanicName, 'Mechanic', 'Mechanic app')] : []),
      notify(trip.order.customerName, 'Customer', 'In-app and email'),
    ],
    driverPreview: {
      title: `New trip assigned · ${trip.tripNumber}`,
      body: `${trip.route} · ${shortDateTime(trip.plannedStart)} · Vehicle ${vehiclePlate}. Open the trip for the details.`,
    },
  }
}

export async function getTripCreation(tripId: string): Promise<TripCreation> {
  return toTripCreation(await getApiTrip(tripId))
}
