import { apiClient } from '@/services/apiClient'
import { vehicleTypeLabels, windowLabel } from './tripLabels'
import { type ApiTripCandidates, toTripCandidates } from './tripCreationApi'
import { type ApiTripDetail, getApiTrip } from './tripsApi'
import type { AssignmentChange, AssignmentInput, TripCandidates, TripWindowChange } from '../types'

/*
 * Change assignment, backed by the Trips module: GET /api/trips/{tripNumber} for the trip, GET
 * /api/trips/{tripNumber}/candidates for who is free in its window (the trip itself left out, so its own team doesn't
 * clash with itself) and PUT /api/trips/{tripNumber}/assignment to assign a draft, reassign or reschedule.
 */

export function toAssignmentChange(trip: ApiTripDetail): AssignmentChange {
  return {
    tripId: trip.tripNumber,
    orderId: trip.order.orderNumber,
    customerName: trip.order.customerName,
    route: trip.route,
    status: trip.status,
    canChange: trip.canBeChanged,
    plannedStart: trip.plannedStart,
    plannedEnd: trip.plannedEnd,
    tripWindow: windowLabel(trip.plannedStart, trip.plannedEnd),
    weightTonnes: trip.cargo.weightKg / 1000,
    vehicleTypeLabel: vehicleTypeLabels[trip.requiredVehicleType] ?? trip.requiredVehicleType,
    current: {
      vehicleId: trip.vehicle?.vehicleId ?? null,
      driverUserId: trip.driver?.userId ?? null,
      mechanicUserId: trip.mechanic?.userId ?? null,
    },
    currentNames: {
      vehicle: trip.vehicle?.plate ?? null,
      driver: trip.driver?.name ?? null,
      mechanic: trip.mechanic?.name ?? null,
    },
  }
}

export async function getAssignmentChange(tripId: string): Promise<AssignmentChange> {
  return toAssignmentChange(await getApiTrip(tripId))
}

/** Every vehicle, driver and mechanic for the trip's window, or for new times when given. */
export async function getChangeCandidates(tripId: string, window: TripWindowChange | null): Promise<TripCandidates> {
  const { data } = await apiClient.get<ApiTripCandidates>(`/trips/${encodeURIComponent(tripId)}/candidates`, {
    params: window ?? undefined,
  })
  return toTripCandidates(data)
}

/**
 * Assigns a draft or changes an assigned trip. The API re-checks every choice under locks and answers 409 when
 * someone was booked in the meantime, or once the driver has started. Resolves to true so `useAction` can tell
 * success from failure.
 */
export async function saveAssignment(tripId: string, input: AssignmentInput): Promise<true> {
  const reason = input.reason.trim()
  await apiClient.put(`/trips/${encodeURIComponent(tripId)}/assignment`, {
    vehicleId: input.vehicleId,
    driverUserId: input.driverUserId,
    mechanicUserId: input.mechanicUserId,
    plannedStart: input.window?.plannedStart,
    plannedEnd: input.window?.plannedEnd,
    reason: reason || undefined,
  })
  return true
}
