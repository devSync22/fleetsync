import { ApiError, apiClient } from '@/services/apiClient';

import type { ApiTrip } from './apiTrip';
import { toTrip, toTripStatus } from './apiTrip';
import { TripNotFoundError } from './tripErrors';
import { getTodayTrip, getTrip, getUpcomingTrips, getWeeklyStats } from './tripsApi';

// jest.setup.ts swaps the trip reads for the mocks; this file tests the real ones.
jest.unmock('@/features/trips/services/tripsApi');
jest.mock('@/services/apiClient', () => ({
  ...jest.requireActual('@/services/apiClient'),
  apiClient: { get: jest.fn() },
}));

const get = jest.mocked(apiClient.get);

const apiTrip: ApiTrip = {
  id: '0193f000-0000-7000-8000-000000000001',
  tripNumber: 'TRP-2208',
  orderId: '0193f000-0000-7000-8000-000000000002',
  orderNumber: 'ORD-1053',
  customerName: 'Colombo Pharma',
  status: 'in-progress',
  stage: 'picked-up',
  scheduledStart: '2026-12-11T04:00:00Z',
  plannedEnd: '2026-12-11T12:00:00Z',
  deliverBy: null,
  distanceKm: 38,
  pickup: { placeName: null, address: 'No. 140, Sri Sangaraja Mawatha', city: 'Colombo 10', contactName: 'Ruwini', contactPhone: '+94771234567' },
  destination: { placeName: 'City Hospital store', address: 'Main Street', city: 'Negombo', contactName: null, contactPhone: null },
  vehicle: { id: 'veh-1', plate: 'WP LB-7702', model: 'Isuzu Elf', capacityTonnes: 3.5, lastOdometerKm: 84210 },
  cargo: { cargoType: 'cartons', description: 'Medicines', weightKg: 2100, unitsCount: 40, unitsDetail: null, handling: 'Keep cool', note: null },
  coordinatorNote: 'Unload at the side gate.',
  people: [
    { userId: null, name: null, role: 'customer', detail: 'Colombo Pharma' },
    { userId: 'usr-mec', name: 'Ishara Bandara', role: 'mechanic', detail: null },
    { userId: 'usr-crd', name: 'Nimal Perera', role: 'coordinator', detail: null },
  ],
  startedAt: '2026-12-11T04:10:00Z',
  startOdometerKm: 84236,
  cargoPickedUpAt: '2026-12-11T04:30:00Z',
  deliveredAt: null,
  completedAt: null,
  endOdometerKm: null,
  cancelledAt: null,
  notes: [],
  issueCount: 0,
};

describe('toTripStatus (status + driver stage, DI-31)', () => {
  it.each([
    ['assigned', 'not-started', 'Assigned'],
    ['in-progress', 'started', 'Started'],
    ['in-progress', 'picked-up', 'Picked up'],
    ['in-progress', 'delivered', 'Delivered'],
    ['completed', 'delivered', 'Completed'],
    ['cancelled', 'started', 'Cancelled'],
  ] as const)('%s + %s → %s', (status, stage, expected) => {
    expect(toTripStatus(status, stage)).toBe(expected);
  });
});

describe('toTrip', () => {
  const trip = toTrip(apiTrip);

  it('uses the trip and order numbers as the app IDs', () => {
    expect(trip).toMatchObject({ id: 'TRP-2208', orderId: 'ORD-1053', status: 'Picked up', pickedUpAt: apiTrip.cargoPickedUpAt });
  });

  it('shows "Not available yet" for draft fields instead of failing', () => {
    expect(trip.people[0]).toMatchObject({ name: 'Not available yet', role: 'Customer', detail: 'Colombo Pharma' });
    expect(trip.destination).toMatchObject({ contactName: 'Not available yet', contactPhone: '' });
  });

  it('falls back to the address and city when there is no place name', () => {
    expect(trip.pickup).toMatchObject({ name: apiTrip.pickup.address, shortName: 'Colombo 10', area: 'Colombo 10' });
    expect(trip.destination.name).toBe('City Hospital store');
  });

  it('adapts the Orders field names (DI-36) and the missing deliver-by', () => {
    expect(trip.cargo).toEqual({ description: 'Medicines', weightTonnes: 2.1, packageCount: 40, packageLabel: 'cartons', handling: ['Keep cool'] });
    expect(trip.deliverBy).toBe(apiTrip.plannedEnd);
    expect(trip.coordinatorNote).toEqual({ authorName: 'Nimal Perera', authorRole: 'coordinator', text: 'Unload at the side gate.' });
    expect(trip.deliveredAt).toBeUndefined();
  });
});

describe('trip reads', () => {
  it('today: 204 means no trip', async () => {
    get.mockResolvedValueOnce({ status: 204, data: '' });
    await expect(getTodayTrip()).resolves.toBeNull();
    expect(get).toHaveBeenCalledWith('/trips/driver/today');
  });

  it('today: maps the trip', async () => {
    get.mockResolvedValueOnce({ status: 200, data: apiTrip });
    await expect(getTodayTrip()).resolves.toMatchObject({ id: 'TRP-2208' });
  });

  it('upcoming: asks for one page of 100 and maps the items', async () => {
    get.mockResolvedValueOnce({ status: 200, data: { items: [apiTrip], page: 1, pageSize: 100, totalCount: 1 } });
    const trips = await getUpcomingTrips();
    expect(get).toHaveBeenCalledWith('/trips/driver/upcoming', { params: { page: 1, pageSize: 100 } });
    expect(trips.map((trip) => trip.id)).toEqual(['TRP-2208']);
  });

  it('week stats come straight from the API', async () => {
    get.mockResolvedValueOnce({ status: 200, data: { tripCount: 3, distanceKm: 214 } });
    await expect(getWeeklyStats()).resolves.toEqual({ tripCount: 3, distanceKm: 214 });
  });

  it('one trip: 404 becomes TripNotFoundError', async () => {
    get.mockRejectedValueOnce(new ApiError('Trip not found', 404, 'trips.not_found'));
    await expect(getTrip('TRP-9999')).rejects.toBeInstanceOf(TripNotFoundError);
    expect(get).toHaveBeenCalledWith('/trips/driver/TRP-9999');
  });

  it('one trip: other errors pass through', async () => {
    const offline = new ApiError('Check your connection and try again.');
    get.mockRejectedValueOnce(offline);
    await expect(getTrip('TRP-2208')).rejects.toBe(offline);
  });
});
