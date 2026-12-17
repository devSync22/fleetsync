import { ApiError, apiClient } from '@/services/apiClient';

import type { ApiTrip } from './apiTrip';
import { toTrip, toTripStatus } from './apiTrip';
import { TripCancelledError, TripNotFoundError } from './tripErrors';
import { addTripNote, confirmPickup, getTodayTrip, getTrip, getUpcomingTrips, getWeeklyStats, startTrip } from './tripsApi';

// jest.setup.ts swaps the trip reads and steps for the mocks; this file tests the real ones.
jest.unmock('@/features/trips/services/tripsApi');
jest.mock('@/services/apiClient', () => ({
  ...jest.requireActual('@/services/apiClient'),
  apiClient: { get: jest.fn(), post: jest.fn() },
}));

const get = jest.mocked(apiClient.get);
const post = jest.mocked(apiClient.post);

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

describe('trip steps', () => {
  /** The fields of a multipart body as [name, value] pairs. */
  const fields = (form: unknown) => [...(form as FormData).entries()];

  it('start: posts only the reading and maps the returned trip', async () => {
    post.mockResolvedValueOnce({ status: 200, data: { ...apiTrip, stage: 'started', cargoPickedUpAt: null } });
    const trip = await startTrip('TRP-2208', { startOdometerKm: 84236, startedAt: '2026-12-11T04:10:00Z' });
    expect(post).toHaveBeenCalledWith('/trips/TRP-2208/start', { startOdometerKm: 84236 });
    expect(trip).toMatchObject({ id: 'TRP-2208', status: 'Started' });
  });

  it("start: the API's rule messages reach the screen unchanged", async () => {
    const belowLast = new ApiError('The reading must be at least 84,210 km.', 400, 'trips.odometer_below_last');
    post.mockRejectedValueOnce(belowLast);
    await expect(startTrip('TRP-2208', { startOdometerKm: 1, startedAt: '' })).rejects.toBe(belowLast);
  });

  it.each([
    ['trips.cancelled', TripCancelledError],
    ['trips.not_found', TripNotFoundError],
  ] as const)('start: %s becomes its own error type', async (code, type) => {
    post.mockRejectedValueOnce(new ApiError('x', 409, code));
    await expect(startTrip('TRP-2208', { startOdometerKm: 84236, startedAt: '' })).rejects.toBeInstanceOf(type);
  });

  it('pickup: posts the API condition value, trimmed fields and the seal as multipart', async () => {
    post.mockResolvedValueOnce({ status: 200, data: apiTrip });
    const trip = await confirmPickup('TRP-2208', {
      pickedUpAt: '2026-12-11T04:30:00Z',
      handedOverBy: '  Ruwini · Warehouse ',
      cargoCondition: 'Fewer than ordered',
      sealNumber: ' 22871 ',
      photos: [],
    });
    const [url, form, config] = post.mock.calls[0];
    expect(url).toBe('/trips/TRP-2208/pickup');
    expect(fields(form)).toEqual([
      ['handedOverBy', 'Ruwini · Warehouse'],
      ['cargoCondition', 'fewer-than-ordered'],
      ['sealNumber', '22871'],
    ]);
    expect(config).toMatchObject({ headers: { 'Content-Type': 'multipart/form-data' } });
    expect(trip.status).toBe('Picked up');
  });

  it('pickup: leaves out a blank seal number', async () => {
    post.mockResolvedValueOnce({ status: 200, data: apiTrip });
    await confirmPickup('TRP-2208', { pickedUpAt: '', handedOverBy: 'Ruwini', cargoCondition: 'All loaded', sealNumber: ' ', photos: [] });
    expect(fields(post.mock.calls[0][1])).toEqual([
      ['handedOverBy', 'Ruwini'],
      ['cargoCondition', 'all-loaded'],
    ]);
  });
});

describe('pickup photos and notes', () => {
  /** Records the parts, because Node's FormData can't hold React Native's { uri, name, type } files. */
  class RecordingFormData {
    parts: [string, unknown][] = [];
    append(name: string, value: unknown) {
      this.parts.push([name, value]);
    }
  }
  const realFormData = globalThis.FormData;
  afterEach(() => {
    globalThis.FormData = realFormData;
  });

  const photo = (name: string) => ({
    id: name,
    uri: `file:///photos/${name}`,
    width: 4032,
    height: 3024,
    mimeType: 'image/heic',
    fileSizeBytes: 4_000_000,
    capturedAt: '2026-12-16T06:00:00.000Z',
    source: 'camera' as const,
  });

  it('pickup: sends the loading photos as compressed JPEGs in upload order, with the long upload timeout', async () => {
    globalThis.FormData = RecordingFormData as unknown as typeof FormData;
    post.mockResolvedValueOnce({ status: 200, data: apiTrip });

    await confirmPickup('TRP-2208', {
      pickedUpAt: '',
      handedOverBy: 'Ruwini',
      cargoCondition: 'All loaded',
      photos: [photo('pallets.heic'), photo('seal.jpg')],
    });

    const [, form, config] = post.mock.calls[0];
    expect((form as unknown as RecordingFormData).parts.filter(([name]) => name === 'photos')).toEqual([
      ['photos', { uri: 'file:///photos/pallets-compressed.jpg', name: 'loading-photo-1.jpg', type: 'image/jpeg' }],
      ['photos', { uri: 'file:///photos/seal-compressed.jpg', name: 'loading-photo-2.jpg', type: 'image/jpeg' }],
    ]);
    expect(config).toMatchObject({ timeout: 120_000 });
  });

  it('pickup: storage unavailable tells the driver to send it without photos', async () => {
    post.mockRejectedValueOnce(new ApiError('Photo storage unavailable', 503, 'trips.storage_unavailable'));
    await expect(
      confirmPickup('TRP-2208', { pickedUpAt: '', handedOverBy: 'Ruwini', cargoCondition: 'All loaded', photos: [] }),
    ).rejects.toThrow('Remove the photos and confirm the pickup without them.');
  });

  it('notes: posts the trimmed text and returns the saved note', async () => {
    const saved = { id: 'note-1', text: 'Gate closed', createdAt: '2026-12-16T06:10:00Z' };
    post.mockResolvedValueOnce({ status: 201, data: saved });

    await expect(addTripNote('TRP-2208', '  Gate closed ')).resolves.toEqual(saved);
    expect(post).toHaveBeenCalledWith('/trips/TRP-2208/notes', { text: 'Gate closed' });
  });

  it('notes: a cancelled trip becomes TripCancelledError', async () => {
    post.mockRejectedValueOnce(new ApiError('x', 409, 'trips.cancelled'));
    await expect(addTripNote('TRP-2208', 'Here')).rejects.toBeInstanceOf(TripCancelledError);
  });
});
