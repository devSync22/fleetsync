import type { SentNotification } from '@/components/shared/NotificationsTable'
import type { ApiLicenceClass, ApiVehicleType } from './services/tripLabels'

export type TripStatus = 'draft' | 'assigned' | 'in-progress' | 'completed' | 'cancelled'

/** One row of the "All trips" table. Draft trips have no vehicle, driver or mechanic yet. */
export interface TripListItem {
  tripId: string
  orderId: string
  customerName: string
  route: string
  vehiclePlate: string | null
  driverName: string | null
  mechanicName: string | null
  /** ISO planned start, for sorting. */
  plannedStart: string
  /** "08:00" today, "22 Oct 07:00" another day. */
  scheduledAt: string
  startedAt: string | null
  startOdometerKm: number | null
  status: TripStatus
  /** Assigned trip that is past its scheduled start. */
  notStartedOnTime?: boolean
  completedToday?: boolean
  endOdometerMissing?: boolean
}

export interface DriverUpdate {
  time: string
  driverName: string
  action: 'started' | 'completed'
  tripId: string
  detail: string
}

export interface AttentionItem {
  kind: 'not-started' | 'notification-not-opened' | 'odometer-missing'
  title: string
  description: string
  action: { label: string; to?: string }
}

/** The Trips page: one status tab of trips, the counts for every tab, the KPIs and the side cards. */
export interface TripsOverview {
  trips: TripListItem[]
  /** Trips in the loaded tab; more than `trips.length` when the tab has over one page. */
  totalCount: number
  counts: Record<TripStatus, number>
  kpis: {
    inProgress: number
    assigned: number
    notStartedOnTime: number
    completedToday: number
    endOdometerMissing: number
  }
  driverUpdates: DriverUpdate[]
  attention: AttentionItem[]
}

export type TripPaymentStatus = 'not-due' | 'awaiting-payment' | 'paid' | 'payment-failed' | 'refunded' | 'no-payment'

export interface LifecycleStep {
  label: string
  detail: string
  time: string | null
  state: 'done' | 'current' | 'upcoming'
}

export interface TripActivity {
  time: string
  title: string
  detail: string
}

export interface TripPerson {
  name: string
  initials: string
  code: string | null
}

export interface TripDetail {
  tripId: string
  status: TripStatus
  orderId: string
  customerName: string
  route: string
  /** Time the driver confirmed pickup; once set the trip can no longer be cancelled. */
  pickedUpAt: string | null
  pickup: { place: string; note: string | null }
  destination: { place: string; note: string | null }
  cargo: string | null
  weight: string | null
  distance: string | null
  tripWindow: string | null
  vehicle: { plate: string; description: string | null } | null
  driver: (TripPerson & { licence: string | null; phone: string | null }) | null
  mechanic: (TripPerson & { workshop: string | null }) | null
  customerContact: string | null
  /** Null when the order can't be read. */
  paymentStatus: TripPaymentStatus | null
  quotedFare: number | null
  odometer: { startKm: number | null; endKm: number | null }
  note: { text: string; addedBy: string } | null
  /** From the API: draft, assigned, or in progress before pickup (DI-06). */
  canCancel: boolean
  /** From the API: draft, or assigned before the driver starts. Opens Change assignment. */
  canChange: boolean
  /** From the API: in progress and the driver sent the proof of delivery (KAN-294). */
  canMarkCompleted: boolean
  /** Set when the coordinator completed the trip for the driver. */
  markedCompleted: { by: string; reason: string } | null
  lifecycle: LifecycleStep[]
  activity: TripActivity[]
}

export type { SentNotification }

/** What the Trip cancelled page shows. */
export interface TripCancellation {
  tripId: string
  orderId: string
  customerName: string
  pickedUp: boolean
  statusWhenCancelled: string
  cancelledBy: string
  reason: string
  vehiclePlate: string | null
  driverName: string | null
  mechanicName: string | null
  startOdometerKm: number | null
  refund: number | null
  notifications: SentNotification[]
  driverPreview: { title: string; body: string }
}

/** What the Trip created page shows. */
export interface TripCreation {
  tripId: string
  orderId: string
  customerName: string
  route: string
  startLabel: string
  tripWindow: string
  cargo: string
  vehiclePlate: string
  driverName: string
  mechanicName: string
  createdBy: string
  notifications: SentNotification[]
  driverPreview: { title: string; body: string }
}

/** A paid order that can be turned into a trip; `orderId` is the order number (ORD-1044). */
export interface ReadyOrder {
  orderId: string
  customerName: string
  route: string
  /** "Colombo 03", the pickup city. */
  origin: string
  pickupLabel: string
  cargoLabel: string
  weightTonnes: number
  /** "22 Oct, 07:00 – 12:30". */
  tripWindow: string
  /** "07:00 – 12:30", or the full window when it crosses midnight. */
  tripHours: string
  distanceKm: number | null
  vehicleType: ApiVehicleType
  /** "Heavy · 9 t", the vehicle type the quotation was priced for. */
  vehicleTypeLabel: string
}

/** Why a candidate can't be used, as its Status badge shows it. */
export type CandidateStatus = 'available' | 'busy' | 'in-maintenance' | 'inactive' | 'not-suitable'

interface Candidate {
  id: string
  available: boolean
  status: CandidateStatus
  /** "On TRP-2301", "Licence expired"…; null when available. */
  reason: string | null
}

export interface VehicleCandidate extends Candidate {
  plate: string
  model: string
  vehicleType: ApiVehicleType
  capacityTonnes: number
  homeBase: string
  odometerKm: number
}

export interface DriverCandidate extends Candidate {
  name: string
  initials: string
  phone: string | null
  licenceClass: ApiLicenceClass
  /** "Heavy", "Light lorry"… */
  licence: string
  lastTripEnded: string
  tripsThisWeek: number
}

export interface MechanicCandidate extends Candidate {
  name: string
  initials: string
  phone: string | null
  overlappingTrips: number
  maxTrips: number
}

/** Every vehicle, active driver and active mechanic for one order's trip window, available ones first. */
export interface TripCandidates {
  vehicles: VehicleCandidate[]
  drivers: DriverCandidate[]
  mechanics: MechanicCandidate[]
}

export interface CreateTripInput {
  orderId: string
  vehicleId: string
  driverUserId: string
  mechanicUserId: string
}

/** An existing trip as Change assignment needs it; ids are the API's, names are for the "Before" column. */
export interface AssignmentChange {
  tripId: string
  orderId: string
  customerName: string
  route: string
  status: TripStatus
  canChange: boolean
  plannedStart: string
  plannedEnd: string
  /** "22 Oct, 07:00 – 12:30". */
  tripWindow: string
  weightTonnes: number
  vehicleTypeLabel: string
  current: { vehicleId: string | null; driverUserId: string | null; mechanicUserId: string | null }
  currentNames: { vehicle: string | null; driver: string | null; mechanic: string | null }
}

/** New times for the trip; both or neither (ISO UTC). */
export interface TripWindowChange {
  plannedStart: string
  plannedEnd: string
}

export interface AssignmentInput {
  vehicleId: string
  driverUserId: string
  mechanicUserId: string
  window: TripWindowChange | null
  /** Required once the trip is assigned; ignored for a draft. */
  reason: string
}
