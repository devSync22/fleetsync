import { NOT_AVAILABLE } from '@/lib/format';

import type { Trip, TripPersonRole, TripStatus, TripStop } from '../types';

/**
 * DriverTripResponse from GET /api/trips/driver/... (docs/design/trips-driver-module-plan.md §3).
 * Fields marked "draft" are null until the owning module provides them (DI-39, DI-40); the app shows
 * "Not available yet" for them, never an error.
 */
export type ApiTrip = {
  id: string;
  tripNumber: string;
  orderId: string;
  orderNumber: string;
  customerName: string;
  status: 'draft' | 'assigned' | 'in-progress' | 'completed' | 'cancelled';
  stage: 'not-started' | 'started' | 'picked-up' | 'delivered';
  scheduledStart: string;
  plannedEnd: string;
  deliverBy: string | null;
  distanceKm: number | null;
  pickup: ApiLocation;
  destination: ApiLocation;
  vehicle: { id: string; plate: string; model: string; capacityTonnes: number; lastOdometerKm: number } | null;
  cargo: {
    cargoType: string;
    description: string;
    weightKg: number;
    unitsCount: number;
    unitsDetail: string | null;
    handling: string | null;
    note: string | null;
  };
  coordinatorNote: string | null;
  people: { userId: string | null; name: string | null; role: 'coordinator' | 'mechanic' | 'customer'; detail: string | null }[];
  startedAt: string | null;
  startOdometerKm: number | null;
  cargoPickedUpAt: string | null;
  deliveredAt: string | null;
  completedAt: string | null;
  endOdometerKm: number | null;
  cancelledAt: string | null;
  notes: { id: string; text: string; createdAt: string }[];
  issueCount: number;
};

type ApiLocation = {
  /** Draft (DI-40). */
  placeName: string | null;
  address: string;
  city: string;
  contactName: string | null;
  contactPhone: string | null;
};

export type ApiPage<T> = { items: T[]; page: number; pageSize: number; totalCount: number };

const IN_PROGRESS_STATUS: Record<ApiTrip['stage'], TripStatus> = {
  'not-started': 'In progress',
  started: 'Started',
  'picked-up': 'Picked up',
  delivered: 'Delivered',
};

const ROLES: Record<ApiTrip['people'][number]['role'], TripPersonRole> = {
  coordinator: 'Coordinator',
  mechanic: 'Mechanic',
  customer: 'Customer',
};

/** The API's status + driver stage (DI-31) as the one status the app's screens use. */
export function toTripStatus(status: ApiTrip['status'], stage: ApiTrip['stage']): TripStatus {
  switch (status) {
    case 'in-progress':
      return IN_PROGRESS_STATUS[stage];
    case 'completed':
      return 'Completed';
    case 'cancelled':
      return 'Cancelled';
    default:
      return 'Assigned';
  }
}

function toStop(location: ApiLocation, contactRole: TripStop['contactRole']): TripStop {
  return {
    name: location.placeName ?? location.address,
    shortName: location.placeName ?? location.city,
    area: location.city,
    address: location.address,
    contactRole,
    contactName: location.contactName ?? NOT_AVAILABLE,
    contactPhone: location.contactPhone ?? '',
  };
}

const orUndefined = <T,>(value: T | null) => value ?? undefined;

/** Maps the API trip onto the app's `Trip`, so the screens built on mock data keep working unchanged. */
export function toTrip(api: ApiTrip): Trip {
  const coordinator = api.people.find((person) => person.role === 'coordinator');
  return {
    id: api.tripNumber,
    orderId: api.orderNumber,
    customerName: api.customerName,
    status: toTripStatus(api.status, api.stage),
    scheduledStart: api.scheduledStart,
    // Orders makes "deliver by" optional; the trip window's end stands in for it (DI-07).
    deliverBy: api.deliverBy ?? api.plannedEnd,
    // The coordinator enters the distance while quoting, so a scheduled trip always has one.
    distanceKm: api.distanceKm ?? 0,
    pickup: toStop(api.pickup, 'Contact'),
    destination: toStop(api.destination, 'Receiver'),
    vehicle: api.vehicle
      ? { ...api.vehicle }
      : { id: '', plate: NOT_AVAILABLE, model: NOT_AVAILABLE, capacityTonnes: 0, lastOdometerKm: 0 },
    cargo: {
      description: api.cargo.description,
      weightTonnes: api.cargo.weightKg / 1000,
      packageCount: api.cargo.unitsCount,
      packageLabel: api.cargo.unitsDetail ?? api.cargo.cargoType,
      handling: api.cargo.handling ? [api.cargo.handling] : [],
    },
    coordinatorNote: api.coordinatorNote
      ? { authorName: coordinator?.name ?? 'Coordinator', authorRole: 'coordinator', text: api.coordinatorNote }
      : undefined,
    people: api.people.map((person) => ({
      id: person.userId ?? `${person.role}-${api.tripNumber}`,
      name: person.name ?? NOT_AVAILABLE,
      role: ROLES[person.role],
      detail: orUndefined(person.detail),
    })),
    startedAt: orUndefined(api.startedAt),
    startOdometerKm: orUndefined(api.startOdometerKm),
    pickedUpAt: orUndefined(api.cargoPickedUpAt),
    deliveredAt: orUndefined(api.deliveredAt),
    cancelledAt: orUndefined(api.cancelledAt),
    completedAt: orUndefined(api.completedAt),
    endOdometerKm: orUndefined(api.endOdometerKm),
    notes: api.notes,
    issueCount: api.issueCount,
  };
}
