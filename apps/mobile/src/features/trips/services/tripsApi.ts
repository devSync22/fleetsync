import { ApiError, apiClient } from '@/services/apiClient';
import { compressPhoto, PHOTO_UPLOAD_TIMEOUT_MS } from '@/services/photoUpload';

import { findMockTrip as findTrip, requireStatus, saveAndReturn } from '../mocks/tripsApiMock';
import { isActiveTrip } from '../tripStatus';
import type { PickupCargoCondition, Trip, TripCompletion, TripLogNote, TripPickup, TripStart, WeeklyStats } from '../types';
import { toTrip, type ApiPage, type ApiTrip } from './apiTrip';
import { TripCancelledError, TripNotFoundError } from './tripErrors';

export { TripCancelledError, TripNotFoundError };

/**
 * Trips service for the signed-in driver.
 * Reads use the FleetSync API (driver only, own trips only):
 * - GET /trips/driver/today (204 = none), /trips/driver/upcoming, /trips/driver/history, /trips/driver/stats/week,
 *   /trips/driver/{tripNumber}
 * - POST /trips/{tripNumber}/start    { startOdometerKm }                               → Started
 * - POST /trips/{tripNumber}/pickup   multipart: handedOverBy, cargoCondition, sealNumber?, photos 0–3 → Picked up
 * - POST /trips/{tripNumber}/notes    { text } (while the trip is in progress)            → the note
 * - POST /trips/{tripNumber}/complete { endOdometerKm } → Completed (KAN-318: only after the proof of delivery)
 * The API checks the step order, the day and the odometer; its messages are shown as they are.
 * The vehicle issue count (recordTripIssue) is still a mock until Maintenance reports issues (DI-41).
 * (Delivered is set by POST /trips/{id}/proof-of-delivery in the proof-of-delivery feature.)
 * Every status change is rejected with 409 once the coordinator has cancelled the trip.
 * Tests swap the reads and steps for `mocks/tripsApiMock.ts` (jest.setup.ts).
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

/** The API values of the "Cargo loaded" answer. */
const PICKUP_CONDITIONS: Record<PickupCargoCondition, string> = {
  'All loaded': 'all-loaded',
  'Fewer than ordered': 'fewer-than-ordered',
  Damaged: 'damaged',
};

/** Start trip: Assigned (today) → Started, with the starting odometer (≥ the vehicle's last reading, checked by the API). */
export async function startTrip(tripId: string, start: TripStart): Promise<Trip> {
  try {
    const { data } = await apiClient.post<ApiTrip>(`/trips/${encodeURIComponent(tripId)}/start`, {
      startOdometerKm: start.startOdometerKm,
    });
    return toTrip(data);
  } catch (error) {
    throw toStepError(error);
  }
}

/** Cargo picked up: Started → Picked up. Locks cancellation (DI-06). */
export async function confirmPickup(tripId: string, pickup: TripPickup): Promise<Trip> {
  const form = new FormData();
  form.append('handedOverBy', pickup.handedOverBy.trim());
  form.append('cargoCondition', PICKUP_CONDITIONS[pickup.cargoCondition]);
  if (pickup.sealNumber?.trim()) form.append('sealNumber', pickup.sealNumber.trim());
  const photos = await Promise.all(
    pickup.photos.map((photo, index) => compressPhoto(photo, `loading-photo-${index + 1}.jpg`)),
  );
  // React Native uploads a { uri, name, type } part as the file at that URI.
  photos.forEach((photo) => form.append('photos', photo as unknown as Blob));
  try {
    const { data } = await apiClient.post<ApiTrip>(`/trips/${encodeURIComponent(tripId)}/pickup`, form, {
      // Replaces the client's JSON default; React Native adds the boundary.
      headers: { 'Content-Type': 'multipart/form-data' },
      timeout: PHOTO_UPLOAD_TIMEOUT_MS,
    });
    return toTrip(data);
  } catch (error) {
    throw toStepError(error);
  }
}

/** Adds a trip note (seen by the coordinator) while the trip is in progress. */
export async function addTripNote(tripId: string, text: string): Promise<TripLogNote> {
  try {
    const { data } = await apiClient.post<TripLogNote>(`/trips/${encodeURIComponent(tripId)}/notes`, { text: text.trim() });
    return data;
  } catch (error) {
    throw toStepError(error);
  }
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

/** What the driver sees for these `errorCode`s; others show the server's own message. */
const STEP_ERRORS: Record<string, string> = {
  'trips.pod_required': 'Send the proof of delivery before completing the trip.',
  'trips.storage_unavailable': 'Photos can’t be saved right now. Remove the photos and confirm the pickup without them.',
};

/** A step's API error as the screens expect it: cancelled and not-found get their own types (useTripAction). */
function toStepError(error: unknown): unknown {
  if (!(error instanceof ApiError)) return error;
  if (error.code === 'trips.cancelled') return new TripCancelledError();
  if (error.code === 'trips.not_found') return new TripNotFoundError();
  const message = error.code ? STEP_ERRORS[error.code] : undefined;
  return message ? new ApiError(message, error.status, error.code, error.extensions) : error;
}

/** Complete trip: Delivered → Completed, with an ending odometer above the starting one (checked by the API). */
export async function completeTrip(tripId: string, completion: TripCompletion): Promise<Trip> {
  try {
    const { data } = await apiClient.post<ApiTrip>(`/trips/${encodeURIComponent(tripId)}/complete`, {
      endOdometerKm: completion.endOdometerKm,
    });
    return toTrip(data);
  } catch (error) {
    throw toStepError(error);
  }
}
