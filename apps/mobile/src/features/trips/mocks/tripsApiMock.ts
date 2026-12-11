import { ApiError } from '@/services/apiClient';

import { TripNotFoundError } from '../services/tripErrors';
import { isActiveTrip, isSameDay } from '../tripStatus';
import type { Trip, WeeklyStats } from '../types';
import { MOCK_SCENARIO, applyMockTripUpdates, createMockTrips, mockWeeklyStats } from './tripMocks';

/**
 * Test double for the trip reads in `services/tripsApi.ts`: the same signatures over the in-memory mock trips.
 * `jest.setup.ts` swaps it in, so screen tests never call the API. The trip steps (start, pickup, notes,
 * complete) still run on these mocks in the app too, until KAN-310 connects them.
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
