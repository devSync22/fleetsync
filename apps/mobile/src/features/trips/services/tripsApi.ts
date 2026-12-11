import { formatDistance } from '@/lib/format';
import { ApiError, apiClient } from '@/services/apiClient';

import { MOCK_CANCEL_AFTER_MS, MOCK_SCENARIO, saveMockTripUpdate } from '../mocks/tripMocks';
import { findMockTrip as findTrip, mockRequest } from '../mocks/tripsApiMock';
import { canStartTrip, isActiveTrip, isHeadingToDestination } from '../tripStatus';
import type { Trip, TripCompletion, TripLogNote, TripPickup, TripStart, TripStatus, WeeklyStats } from '../types';
import { validateHandedOverBy, validateSealNumber, validateStartOdometer, validateTripNote } from '../validation';
import { toTrip, type ApiPage, type ApiTrip } from './apiTrip';
import { TripCancelledError, TripNotFoundError } from './tripErrors';

export { TripCancelledError, TripNotFoundError };

/**
 * Trips service for the signed-in driver.
 * Reads use the FleetSync API (driver only, own trips only):
 * - GET /trips/driver/today (204 = none), /trips/driver/upcoming, /trips/driver/history, /trips/driver/stats/week,
 *   /trips/driver/{tripNumber}
 * The trip steps below still run on the mocks until KAN-310 connects them:
 * - POST /trips/{id}/start        { startOdometerKm }                          → Started
 * - POST /trips/{id}/pickup       multipart: fields + loading photos           → Picked up
 * - POST /trips/{id}/notes        { text }
 * - POST /trips/{id}/complete     { endOdometerKm }                            → Completed
 * (Delivered is set by POST /trips/{id}/proof-of-delivery in the proof-of-delivery feature.)
 * Every status change is rejected with 409 once the coordinator has cancelled the trip.
 * Tests swap the reads for `mocks/tripsApiMock.ts` (jest.setup.ts).
 */

// shortcut: one page of 100 (the API maximum) instead of paging; add "load more" when a driver has more trips.
const LIST_PARAMS = { page: 1, pageSize: 100 };

async function getTripPage(path: string): Promise<Trip[]> {
  const { data } = await apiClient.get<ApiPage<ApiTrip>>(path, { params: LIST_PARAMS });
  return data.items.map(toTrip);
}

/**
 * Today's trip: one in progress, otherwise the one assigned today, otherwise the one completed today (shown with
 * its Completed badge). Cancelled trips are left out. Null when there is none (204).
 */
export async function getTodayTrip(): Promise<Trip | null> {
  const response = await apiClient.get<ApiTrip | ''>('/trips/driver/today');
  return response.status === 204 || !response.data ? null : toTrip(response.data);
}

/** Assigned trips on later days, soonest first. */
export function getUpcomingTrips(): Promise<Trip[]> {
  return getTripPage('/trips/driver/upcoming');
}

/** Trip history: Completed and Cancelled trips, newest first. */
export function getTripHistory(): Promise<Trip[]> {
  return getTripPage('/trips/driver/history');
}

/** Trips completed since Monday and the distance driven. */
export async function getWeeklyStats(): Promise<WeeklyStats> {
  const { data } = await apiClient.get<WeeklyStats>('/trips/driver/stats/week');
  return data;
}

/** One of the driver's trips by number; TripNotFoundError when it isn't theirs or doesn't exist. */
export async function getTrip(tripId: string): Promise<Trip> {
  if (!tripId) throw new TripNotFoundError();
  try {
    const { data } = await apiClient.get<ApiTrip>(`/trips/driver/${encodeURIComponent(tripId)}`);
    return toTrip(data);
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) throw new TripNotFoundError();
    throw error;
  }
}

/** Server-side status check for a change: cancelled → 409 TripCancelledError, wrong step → 409. */
function requireStatus(trip: Trip, allowed: (trip: Trip) => boolean, message: string) {
  if (trip.status === 'Cancelled') throw new TripCancelledError();
  if (!allowed(trip)) throw new ApiError(message, 409);
}

function saveAndReturn(trip: Trip, update: Partial<Trip>): Trip {
  saveMockTripUpdate(trip.id, update);
  return { ...trip, ...update };
}

/** Start trip: Assigned (today) → Started, with the starting odometer. */
export async function startTrip(tripId: string, start: TripStart): Promise<Trip> {
  await mockRequest();
  const trip = findTrip(tripId);
  requireStatus(trip, (t) => canStartTrip(t, new Date()), 'This trip can’t be started now.');
  const odometerError = validateStartOdometer(String(start.startOdometerKm), trip.vehicle.lastOdometerKm);
  if (odometerError) throw new ApiError(odometerError, 422);

  if (MOCK_SCENARIO === 'cancelMidTrip') {
    // Mock only: stands in for the coordinator cancelling from the web app.
    setTimeout(
      () => saveMockTripUpdate(tripId, { status: 'Cancelled', cancelledAt: new Date().toISOString() }),
      MOCK_CANCEL_AFTER_MS,
    );
  }
  return saveAndReturn(trip, { status: 'Started', ...start });
}

/** Cargo picked up: Started → Picked up. */
export async function confirmPickup(tripId: string, pickup: TripPickup): Promise<Trip> {
  await mockRequest();
  const trip = findTrip(tripId);
  requireStatus(trip, (t) => t.status === 'Started', 'The cargo has already been picked up.');
  const fieldError = validateHandedOverBy(pickup.handedOverBy) ?? validateSealNumber(pickup.sealNumber ?? '');
  if (fieldError) throw new ApiError(fieldError, 422);
  return saveAndReturn(trip, { status: 'Picked up', pickedUpAt: pickup.pickedUpAt });
}

/** Adds a trip note (seen by the coordinator) while the trip is active. */
export async function addTripNote(tripId: string, text: string): Promise<TripLogNote> {
  await mockRequest();
  const trip = findTrip(tripId);
  requireStatus(trip, isActiveTrip, 'Notes can only be added during the trip.');
  const error = validateTripNote(text);
  if (error) throw new ApiError(error, 422);
  const note: TripLogNote = { id: `note-${Date.now()}`, text: text.trim(), createdAt: new Date().toISOString() };
  saveMockTripUpdate(tripId, { notes: [...trip.notes, note] });
  return note;
}

/**
 * Mock only: marks the trip Delivered when the proof-of-delivery service accepts a submission. With the
 * real API the backend does this itself, so this function is removed and screens just reload the trip.
 */
export async function recordTripDelivered(tripId: string, deliveredAt: string): Promise<TripStatus> {
  const trip = findTrip(tripId);
  requireStatus(trip, isHeadingToDestination, 'Proof of delivery can only be sent after the cargo is picked up.');
  return saveAndReturn(trip, { status: 'Delivered', deliveredAt }).status;
}

/**
 * Mock only: counts a vehicle issue on the trip when the vehicle-issues service accepts a report
 * ("Issues" on Complete trip and Trip history). With the real API the backend counts it; remove this then.
 */
export async function recordTripIssue(tripId: string): Promise<Trip> {
  const trip = findTrip(tripId);
  requireStatus(trip, isActiveTrip, 'Issues can only be reported during the trip.');
  return saveAndReturn(trip, { issueCount: trip.issueCount + 1 });
}

/** Complete trip: Delivered → Completed, with an ending odometer above the starting one. */
export async function completeTrip(tripId: string, completion: TripCompletion): Promise<Trip> {
  await mockRequest();
  const trip = findTrip(tripId);
  requireStatus(trip, (t) => t.status === 'Delivered', 'Send the proof of delivery before completing the trip.');
  if (trip.startOdometerKm !== undefined && completion.endOdometerKm <= trip.startOdometerKm) {
    throw new ApiError(`The ending odometer must be more than ${formatDistance(trip.startOdometerKm)}.`, 422);
  }
  return saveAndReturn(trip, { status: 'Completed', ...completion });
}
