import { ApiError } from '@/services/apiClient';

import { TripCancelledError, TripNotFoundError } from '../services/tripErrors';
import { canStartTrip, isActiveTrip, isSameDay } from '../tripStatus';
import type { Trip, TripLogNote, TripPickup, TripStart, WeeklyStats } from '../types';
import { validateHandedOverBy, validateSealNumber, validateStartOdometer, validateTripNote } from '../validation';
import {
  MOCK_CANCEL_AFTER_MS,
  MOCK_SCENARIO,
  applyMockTripUpdates,
  createMockTrips,
  mockWeeklyStats,
  saveMockTripUpdate,
} from './tripMocks';

/**
 * Test double for the trip reads and steps in `services/tripsApi.ts`: the same signatures over the in-memory mock
 * trips. `jest.setup.ts` swaps it in, so screen tests never call the API. The issue count still runs on these mocks
 * in the app too, until Maintenance reports vehicle issues (DI-41).
 */

const MOCK_LATENCY_MS = 600;

export async function mockRequest() {
  await new Promise<void>((resolve) => setTimeout(resolve, MOCK_LATENCY_MS));
  if (MOCK_SCENARIO === 'error') {
    throw new ApiError('Check your connection and try again.');
  }
}

function driverTrips(now: Date): Trip[] {
  const trips = applyMockTripUpdates(createMockTrips(now));
  if (MOCK_SCENARIO === 'noTripToday') {
    return trips.filter((trip) => !isSameDay(trip.scheduledStart, now));
  }
  return trips;
}

export function findMockTrip(tripId: string): Trip {
  const trip = driverTrips(new Date()).find((candidate) => candidate.id === tripId);
  if (!trip) throw new TripNotFoundError();
  return trip;
}

const isOpen = (trip: Trip) => trip.status === 'Assigned' || isActiveTrip(trip);
const byStart = (a: Trip, b: Trip) => a.scheduledStart.localeCompare(b.scheduledStart);
/** Open trips first, then by start time — so a trip completed earlier today doesn't hide the next one. */
const openFirst = (a: Trip, b: Trip) => Number(isOpen(b)) - Number(isOpen(a)) || byStart(a, b);

export async function getTodayTrip(): Promise<Trip | null> {
  await mockRequest();
  const now = new Date();
  return (
    driverTrips(now)
      .filter((trip) => trip.status !== 'Cancelled' && isSameDay(trip.scheduledStart, now))
      .sort(openFirst)[0] ?? null
  );
}

export async function getUpcomingTrips(): Promise<Trip[]> {
  await mockRequest();
  const now = new Date();
  const endOfToday = new Date(now);
  endOfToday.setHours(23, 59, 59, 999);
  return driverTrips(now)
    .filter((trip) => trip.status === 'Assigned' && new Date(trip.scheduledStart) > endOfToday)
    .sort(byStart);
}

export async function getTripHistory(): Promise<Trip[]> {
  await mockRequest();
  return driverTrips(new Date())
    .filter((trip) => trip.status === 'Completed' || trip.status === 'Cancelled')
    .sort((a, b) => byStart(b, a));
}

export async function getWeeklyStats(): Promise<WeeklyStats> {
  await mockRequest();
  return mockWeeklyStats;
}

export async function getTrip(tripId: string): Promise<Trip> {
  await mockRequest();
  return findMockTrip(tripId);
}

/** Mock status check for a change: cancelled → TripCancelledError, wrong step → 409. */
export function requireStatus(trip: Trip, allowed: (trip: Trip) => boolean, message: string) {
  if (trip.status === 'Cancelled') throw new TripCancelledError();
  if (!allowed(trip)) throw new ApiError(message, 409);
}

export function saveAndReturn(trip: Trip, update: Partial<Trip>): Trip {
  saveMockTripUpdate(trip.id, update);
  return { ...trip, ...update };
}

export async function startTrip(tripId: string, start: TripStart): Promise<Trip> {
  await mockRequest();
  const trip = findMockTrip(tripId);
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

export async function confirmPickup(tripId: string, pickup: TripPickup): Promise<Trip> {
  await mockRequest();
  const trip = findMockTrip(tripId);
  requireStatus(trip, (t) => t.status === 'Started', 'The cargo has already been picked up.');
  const fieldError = validateHandedOverBy(pickup.handedOverBy) ?? validateSealNumber(pickup.sealNumber ?? '');
  if (fieldError) throw new ApiError(fieldError, 422);
  return saveAndReturn(trip, { status: 'Picked up', pickedUpAt: pickup.pickedUpAt });
}

export async function addTripNote(tripId: string, text: string): Promise<TripLogNote> {
  await mockRequest();
  const trip = findMockTrip(tripId);
  requireStatus(trip, isActiveTrip, 'Notes can only be added during the trip.');
  const error = validateTripNote(text);
  if (error) throw new ApiError(error, 422);
  const note: TripLogNote = { id: `note-${Date.now()}`, text: text.trim(), createdAt: new Date().toISOString() };
  saveMockTripUpdate(tripId, { notes: [...trip.notes, note] });
  return note;
}
