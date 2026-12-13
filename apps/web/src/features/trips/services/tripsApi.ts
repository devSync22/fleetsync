import { ApiError, apiClient } from '@/services/apiClient'
import { dayTime, inSentence, localDay, shortDate, shortDateTime, timeOf } from '@/lib/localTime'
import type {
  AttentionItem,
  DriverUpdate,
  LifecycleStep,
  SentNotification,
  TripActivity,
  TripCancellation,
  TripDetail,
  TripListItem,
  TripPaymentStatus,
  TripsOverview,
  TripStatus,
} from '../types'

/*
 * The coordinator's trip screens, backed by the Trips module (docs/design/trips-availability-plan.md §7):
 * the Trips list, Trip details and Cancel trip. The API sends ISO dates, numbers and enum values; this file turns
 * them into the labels the components show, so the components never see the wire format.
 * Create trip still uses mock data (tripCreationApi.ts) until slice 5b.
 */

/** One tab is loaded at a time; the API's maximum page size. */
export const TRIPS_PAGE_SIZE = 100

// ---- What the API sends ------------------------------------------------------

type ApiStage = 'not-started' | 'started' | 'picked-up' | 'delivered'
type ApiEventType =
  | 'created'
  | 'assigned'
  | 'reassigned'
  | 'rescheduled'
  | 'started'
  | 'picked-up'
  | 'delivered'
  | 'completed'
  | 'cancelled'
type ApiVehicleType = 'light-5' | 'heavy-9' | 'heavy-14'
type ApiLicenceClass = 'light' | 'light-lorry' | 'heavy' | 'heavy-trailer'
type ApiCargoType = 'pallets' | 'bags' | 'cartons' | 'loose-items'

interface ApiPersonRef {
  userId: string
  name: string
}

interface ApiTripListItem {
  tripId: string
  tripNumber: string
  orderNumber: string
  customerName: string
  route: string
  status: TripStatus
  stage: ApiStage
  plannedStart: string
  plannedEnd: string
  vehicle: { vehicleId: string; plate: string } | null
  driver: ApiPersonRef | null
  mechanic: ApiPersonRef | null
  startedAt: string | null
  startOdometerKm: number | null
  cargoPickedUpAt: string | null
  completedAt: string | null
  notStartedOnTime: boolean
  endOdometerMissing: boolean
  completedToday: boolean
}

interface ApiTripList {
  items: ApiTripListItem[]
  page: number
  pageSize: number
  totalCount: number
  counts: { all: number; draft: number; assigned: number; inProgress: number; completed: number; cancelled: number }
}

interface ApiAttention {
  attention: { kind: 'not-started' | 'odometer-missing'; tripNumber: string; title: string; description: string; since: string }[]
  driverUpdates: { time: string; driverName: string; action: 'started' | 'completed'; tripNumber: string; detail: string }[]
  completedToday: number
}

interface ApiStop {
  address: string
  city: string
  contactName: string | null
  contactPhone: string | null
}

interface ApiAssignment {
  vehicle: { vehicleId: string; plate: string }
  driver: ApiPersonRef
  mechanic: ApiPersonRef
  assignedBy: ApiPersonRef
  assignedAt: string
  endedAt: string | null
  reason: string | null
}

export interface ApiTripDetail {
  tripId: string
  tripNumber: string
  status: TripStatus
  stage: ApiStage
  order: {
    orderId: string
    orderNumber: string
    customerName: string
    contactName: string | null
    contactPhone: string | null
    contactEmail: string | null
    orderStatus: string | null
    paymentStatus: string | null
    quotedTotal: number | null
  }
  route: string
  pickup: ApiStop
  destination: ApiStop
  deliverBy: string | null
  cargo: {
    type: ApiCargoType
    description: string
    weightKg: number
    unitsCount: number
    unitsDetail: string | null
    handling: string | null
    note: string | null
  }
  distanceKm: number | null
  requiredVehicleType: ApiVehicleType
  plannedStart: string
  plannedEnd: string
  vehicle: { vehicleId: string; plate: string; description: string; vehicleType: ApiVehicleType } | null
  driver: { userId: string; name: string; phone: string | null; licenceClass: ApiLicenceClass | null } | null
  mechanic: { userId: string; name: string; phone: string | null } | null
  note: { text: string; addedBy: string } | null
  createdBy: ApiPersonRef
  createdAt: string
  progress: {
    startedAt: string | null
    startOdometerKm: number | null
    cargoPickedUpAt: string | null
    pickupHandedOverBy: string | null
    pickupCargoCondition: string | null
    pickupSealNumber: string | null
    deliveredAt: string | null
    completedAt: string | null
    endOdometerKm: number | null
  }
  cancellation: { cancelledAt: string; cancelledBy: ApiPersonRef; reason: string } | null
  canBeChanged: boolean
  canBeCancelled: boolean
  assignments: ApiAssignment[]
  activity: { type: ApiEventType; occurredAt: string; actorName: string | null; detail: string | null }[]
}

export interface ApiTripCancellation {
  tripId: string
  tripNumber: string
  orderNumber: string
  customerName: string
  statusWhenCancelled: TripStatus
  stageWhenCancelled: ApiStage
  cancelledAt: string
  cancelledBy: ApiPersonRef
  reason: string
  vehiclePlate: string | null
  driverName: string | null
  mechanicName: string | null
  startOdometerKm: number | null
  awaitsRefund: boolean
  refundAmount: number | null
  notified: { userId: string; name: string; role: string }[]
}

// ---- Labels ------------------------------------------------------------------

const km = (value: number) => `${value.toLocaleString('en-LK')} km`

export function initialsOf(name: string) {
  return name
    .split(' ')
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0].toUpperCase())
    .join('')
}

/** "08:00" for today, "22 Oct 07:00" for another day: the table's Scheduled and Started columns. */
export function tableTime(iso: string): string {
  return localDay(iso) === localDay(new Date()) ? timeOf(iso) : `${shortDate(iso)} ${timeOf(iso)}`
}

/** "22 Oct, 07:00 – 12:30", or both dates when the window crosses midnight. */
export function windowLabel(start: string, end: string): string {
  return localDay(start) === localDay(end)
    ? `${shortDateTime(start)} – ${timeOf(end)}`
    : `${shortDateTime(start)} – ${shortDateTime(end)}`
}

/** 11500 kg → "11.5 t", 800 kg → "800 kg". */
export function weightLabel(kg: number): string {
  if (kg < 1000) return `${kg.toLocaleString('en-LK')} kg`
  return `${(kg / 1000).toLocaleString('en-LK', { maximumFractionDigits: 1 })} t`
}

const cargoNouns: Record<ApiCargoType, string> = { pallets: 'pallets', bags: 'bags', cartons: 'cartons', 'loose-items': 'items' }

const vehicleTypeLabels: Record<ApiVehicleType, string> = { 'light-5': 'Light · 5 t', 'heavy-9': 'Heavy · 9 t', 'heavy-14': 'Heavy · 14 t' }

const licenceLabels: Record<ApiLicenceClass, string> = {
  light: 'light vehicle licence',
  'light-lorry': 'light lorry licence',
  heavy: 'heavy vehicle licence',
  'heavy-trailer': 'heavy trailer licence',
}

const paymentStatuses: TripPaymentStatus[] = ['not-due', 'awaiting-payment', 'paid', 'payment-failed', 'refunded', 'no-payment']

function paymentStatusOf(value: string | null): TripPaymentStatus | null {
  return paymentStatuses.find((status) => status === value) ?? null
}

const place = (stop: ApiStop) => `${stop.address}, ${stop.city}`

const joinDot = (...parts: (string | null | undefined)[]) => parts.filter(Boolean).join(' · ')

// ---- List and attention ------------------------------------------------------

export function toListItem(item: ApiTripListItem): TripListItem {
  return {
    tripId: item.tripNumber,
    orderId: item.orderNumber,
    customerName: item.customerName,
    route: item.route,
    vehiclePlate: item.vehicle?.plate ?? null,
    driverName: item.driver?.name ?? null,
    mechanicName: item.mechanic?.name ?? null,
    plannedStart: item.plannedStart,
    scheduledAt: tableTime(item.plannedStart),
    startedAt: item.startedAt ? tableTime(item.startedAt) : null,
    startOdometerKm: item.startOdometerKm,
    status: item.status,
    notStartedOnTime: item.notStartedOnTime,
    completedToday: item.completedToday,
    endOdometerMissing: item.endOdometerMissing,
  }
}

function toAttentionItem(item: ApiAttention['attention'][number]): AttentionItem {
  return {
    kind: item.kind,
    title: item.title,
    description: item.description,
    action:
      item.kind === 'not-started'
        ? { label: 'Open chat', to: `/coordinator/chat?trip=${item.tripNumber}` }
        : { label: 'View trip', to: `/coordinator/trips/${item.tripNumber}` },
  }
}

function toDriverUpdate(update: ApiAttention['driverUpdates'][number]): DriverUpdate {
  return {
    time: tableTime(update.time),
    driverName: update.driverName,
    action: update.action,
    tripId: update.tripNumber,
    detail: update.detail,
  }
}

/** One tab of the Trips page (newest planned start first), the tab counts, the KPIs and "Needs attention". */
export async function getTripsOverview(status: TripStatus): Promise<TripsOverview> {
  const [list, attention] = await Promise.all([
    apiClient.get<ApiTripList>('/trips', { params: { status, pageSize: TRIPS_PAGE_SIZE } }),
    apiClient.get<ApiAttention>('/trips/attention'),
  ])
  const { counts } = list.data
  const items = attention.data.attention
  return {
    trips: list.data.items.map(toListItem),
    totalCount: list.data.totalCount,
    counts: {
      draft: counts.draft,
      assigned: counts.assigned,
      'in-progress': counts.inProgress,
      completed: counts.completed,
      cancelled: counts.cancelled,
    },
    kpis: {
      inProgress: counts.inProgress,
      assigned: counts.assigned,
      notStartedOnTime: items.filter((a) => a.kind === 'not-started').length,
      completedToday: attention.data.completedToday,
      endOdometerMissing: items.filter((a) => a.kind === 'odometer-missing').length,
    },
    driverUpdates: attention.data.driverUpdates.map(toDriverUpdate),
    attention: items.map(toAttentionItem),
  }
}

// ---- Details -----------------------------------------------------------------

function lifecycleOf(trip: ApiTripDetail): LifecycleStep[] {
  const { progress } = trip
  const firstAssignment = trip.assignments.at(-1) ?? null
  const current = trip.assignments.find((a) => a.endedAt === null) ?? null
  const time = (iso: string | null) => (iso ? dayTime(iso) : null)

  const draft: LifecycleStep = { label: 'Draft', detail: `Created by ${trip.createdBy.name}`, time: dayTime(trip.createdAt), state: 'done' }
  const assigned: LifecycleStep = {
    label: 'Assigned',
    detail: current ? `${current.vehicle.plate} · ${current.driver.name}` : 'Waiting for vehicle, driver and mechanic',
    time: time(firstAssignment?.assignedAt ?? null),
    state: firstAssignment ? 'done' : 'upcoming',
  }
  const started: LifecycleStep = {
    label: 'In progress',
    detail: progress.startOdometerKm !== null ? `Started at ${km(progress.startOdometerKm)}` : 'Driver has not started',
    time: progress.startedAt ? dayTime(progress.startedAt) : dayTime(trip.plannedStart),
    state: progress.startedAt ? 'done' : 'upcoming',
  }
  const pickedUp: LifecycleStep = {
    label: 'Cargo picked up',
    detail: progress.cargoPickedUpAt
      ? joinDot(progress.pickupHandedOverBy ? `Handed over by ${progress.pickupHandedOverBy}` : null,
          progress.pickupSealNumber ? `seal ${progress.pickupSealNumber}` : null) || 'Cargo loaded'
      : 'Not picked up yet',
    time: time(progress.cargoPickedUpAt),
    state: progress.cargoPickedUpAt ? 'done' : 'upcoming',
  }

  if (trip.status === 'cancelled') {
    const reached = [draft, assigned, started, pickedUp].filter((step) => step.state === 'done')
    return [
      ...reached,
      {
        label: 'Cancelled',
        detail: trip.cancellation ? `By ${trip.cancellation.cancelledBy.name}` : 'Trip cancelled',
        time: time(trip.cancellation?.cancelledAt ?? null),
        state: 'current',
      },
    ]
  }

  const completed: LifecycleStep = {
    label: 'Completed',
    detail:
      progress.endOdometerKm !== null
        ? `End odometer ${km(progress.endOdometerKm)}`
        : progress.deliveredAt
          ? 'Delivered · waiting for end odometer'
          : 'Waiting for delivery',
    time: time(progress.completedAt),
    state: progress.completedAt ? 'done' : 'upcoming',
  }

  const steps = [draft, assigned, started, pickedUp, completed]
  // The first step not done yet is the current one (the trip is waiting on it).
  const next = steps.findIndex((step) => step.state !== 'done')
  return next === -1 ? steps : steps.map((step, i) => (i === next - 1 ? { ...step, state: 'current' as const } : step))
}

function activityOf(trip: ApiTripDetail): TripActivity[] {
  return trip.activity.map((event) => {
    const actor = event.actorName ?? 'FleetSync'
    const assignment = trip.assignments.find((a) => a.assignedAt === event.occurredAt)
    const team = assignment ? `${assignment.vehicle.plate}, ${assignment.driver.name} and ${assignment.mechanic.name}` : null
    const odometer = (prefix: string) => {
      const value = Number.parseInt(event.detail ?? '', 10)
      return Number.isNaN(value) ? '' : `${prefix} ${km(value)}`
    }
    const rescheduledTo = () => {
      const [start, end] = (event.detail ?? '').split(' – ')
      return start && end && !Number.isNaN(Date.parse(start)) && !Number.isNaN(Date.parse(end))
        ? `New window ${windowLabel(start, end)}`
        : ''
    }

    const lines: Record<ApiEventType, [string, string]> = {
      created: [`${actor} created the trip`, `For ${trip.order.orderNumber}`],
      assigned: [`${actor} assigned the trip`, team ? `Assigned ${team}` : ''],
      reassigned: [`${actor} changed the assignment`, joinDot(team ? `Now ${team}` : null, event.detail ? `Reason: ${event.detail}` : null)],
      rescheduled: [`${actor} changed the trip window`, rescheduledTo()],
      started: [`${actor} started the trip`, odometer('Start odometer')],
      'picked-up': [`${actor} picked up the cargo`, 'Driver app'],
      delivered: [`${actor} delivered the cargo`, 'Driver app'],
      completed: [`${actor} completed the trip`, odometer('End odometer')],
      cancelled: [`${actor} cancelled the trip`, event.detail ? `Reason: ${event.detail}` : ''],
    }
    const [title, detail] = lines[event.type] ?? [`${actor} updated the trip`, event.detail ?? '']
    return { time: dayTime(event.occurredAt), title, detail }
  })
}

export function toTripDetail(trip: ApiTripDetail): TripDetail {
  const { order, progress, cargo } = trip
  const deliverBy = trip.deliverBy ? `Deliver by ${shortDateTime(trip.deliverBy)}` : null
  return {
    tripId: trip.tripNumber,
    status: trip.status,
    orderId: order.orderNumber,
    customerName: order.customerName,
    route: trip.route,
    pickedUpAt: progress.cargoPickedUpAt ? inSentence(dayTime(progress.cargoPickedUpAt)) : null,
    pickup: { place: place(trip.pickup), note: `Scheduled ${shortDateTime(trip.plannedStart)}` },
    destination: {
      place: place(trip.destination),
      note: joinDot(deliverBy, trip.destination.contactName) || null,
    },
    cargo: `${cargo.description}, ${cargo.unitsCount} ${cargoNouns[cargo.type] ?? 'units'}`,
    weight: weightLabel(cargo.weightKg),
    distance: trip.distanceKm !== null ? km(trip.distanceKm) : null,
    tripWindow: windowLabel(trip.plannedStart, trip.plannedEnd),
    vehicle: trip.vehicle
      ? { plate: trip.vehicle.plate, description: joinDot(trip.vehicle.description, vehicleTypeLabels[trip.vehicle.vehicleType]) }
      : null,
    driver: trip.driver
      ? {
          name: trip.driver.name,
          initials: initialsOf(trip.driver.name),
          code: null,
          licence: trip.driver.licenceClass ? licenceLabels[trip.driver.licenceClass] : null,
          phone: trip.driver.phone,
        }
      : null,
    mechanic: trip.mechanic
      ? { name: trip.mechanic.name, initials: initialsOf(trip.mechanic.name), code: null, workshop: null }
      : null,
    customerContact: joinDot(order.contactName, order.contactPhone) || null,
    paymentStatus: paymentStatusOf(order.paymentStatus),
    quotedFare: order.quotedTotal,
    odometer: { startKm: progress.startOdometerKm, endKm: progress.endOdometerKm },
    note: trip.note ? { text: trip.note.text, addedBy: `Added by ${trip.note.addedBy}` } : null,
    canCancel: trip.canBeCancelled,
    lifecycle: lifecycleOf(trip),
    activity: activityOf(trip),
  }
}

async function getApiTrip(tripId: string): Promise<ApiTripDetail> {
  const { data } = await apiClient.get<ApiTripDetail>(`/trips/${encodeURIComponent(tripId)}`)
  return data
}

export async function getTripDetail(tripId: string): Promise<TripDetail> {
  return toTripDetail(await getApiTrip(tripId))
}

// ---- Cancel ------------------------------------------------------------------

/** "Assigned", "In progress, before pickup" or "Draft": what the page says the trip was when it was cancelled. */
function statusWhenCancelledLabel(status: TripStatus, stage: ApiStage): string {
  if (status === 'in-progress' || stage !== 'not-started') return 'In progress, before pickup'
  return status === 'assigned' ? 'Assigned' : 'Draft'
}

const sentTo: Record<string, string> = { driver: 'Driver app', mechanic: 'Mechanic app', customer: 'In-app and email' }
const roleLabels: Record<string, string> = { driver: 'Driver', mechanic: 'Mechanic', customer: 'Customer' }

function notificationsOf(people: { name: string; role: string }[], at: string): SentNotification[] {
  return people.map((person) => ({
    name: person.name,
    initials: initialsOf(person.name),
    role: roleLabels[person.role] ?? person.role,
    sentTo: sentTo[person.role] ?? 'In-app',
    sentAt: timeOf(at),
    // Read status isn't tracked for trip notifications yet, so the page says they were sent.
    status: 'sent',
  }))
}

function driverPreview(tripNumber: string, reason: string) {
  return {
    title: `Trip cancelled · ${tripNumber}`,
    body: `${reason} Stop the trip and contact your coordinator for next steps.`,
  }
}

/** The POST /cancel response, as the Trip cancelled page shows it. */
export function toCancellation(data: ApiTripCancellation): TripCancellation {
  return {
    tripId: data.tripNumber,
    orderId: data.orderNumber,
    customerName: data.customerName,
    pickedUp: false,
    statusWhenCancelled: statusWhenCancelledLabel(data.statusWhenCancelled, data.stageWhenCancelled),
    cancelledBy: `${data.cancelledBy.name} · ${inSentence(dayTime(data.cancelledAt))}`,
    reason: data.reason,
    vehiclePlate: data.vehiclePlate,
    driverName: data.driverName,
    mechanicName: data.mechanicName,
    startOdometerKm: data.startOdometerKm,
    refund: data.awaitsRefund ? data.refundAmount : null,
    notifications: notificationsOf(data.notified, data.cancelledAt),
    driverPreview: driverPreview(data.tripNumber, data.reason),
  }
}

/**
 * A cancelled trip's details, as the Trip cancelled page shows it (the page can be reloaded, so it doesn't rely
 * on the POST response). The people told are the ones the API notifies: the driver, mechanic and customer.
 */
export function cancellationFromDetail(trip: ApiTripDetail): TripCancellation {
  const cancellation = trip.cancellation
  if (trip.status !== 'cancelled' || !cancellation) {
    throw new ApiError(`Trip ${trip.tripNumber} has not been cancelled.`, 404)
  }

  const current = trip.assignments.find((a) => a.endedAt === null) ?? trip.assignments[0] ?? null
  const stage: ApiStage = trip.progress.startedAt ? 'started' : 'not-started'
  const status: TripStatus = trip.progress.startedAt ? 'in-progress' : current ? 'assigned' : 'draft'
  const people = [
    ...(current ? [{ name: current.driver.name, role: 'driver' }, { name: current.mechanic.name, role: 'mechanic' }] : []),
    { name: trip.order.customerName, role: 'customer' },
  ]

  return {
    tripId: trip.tripNumber,
    orderId: trip.order.orderNumber,
    customerName: trip.order.customerName,
    pickedUp: false,
    statusWhenCancelled: statusWhenCancelledLabel(status, stage),
    cancelledBy: `${cancellation.cancelledBy.name} · ${inSentence(dayTime(cancellation.cancelledAt))}`,
    reason: cancellation.reason,
    vehiclePlate: current?.vehicle.plate ?? null,
    driverName: current?.driver.name ?? null,
    mechanicName: current?.mechanic.name ?? null,
    startOdometerKm: trip.progress.startOdometerKm,
    refund: trip.order.paymentStatus === 'paid' ? trip.order.quotedTotal : null,
    notifications: notificationsOf(people, cancellation.cancelledAt),
    driverPreview: driverPreview(trip.tripNumber, cancellation.reason),
  }
}

/** Cancels the trip and its order (refused once the cargo is picked up: `trips.cargo_picked_up`). */
export async function cancelTrip(tripId: string, reason: string): Promise<TripCancellation> {
  const { data } = await apiClient.post<ApiTripCancellation>(`/trips/${encodeURIComponent(tripId)}/cancel`, {
    reason: reason.trim(),
  })
  return toCancellation(data)
}

export async function getTripCancellation(tripId: string): Promise<TripCancellation> {
  return cancellationFromDetail(await getApiTrip(tripId))
}
