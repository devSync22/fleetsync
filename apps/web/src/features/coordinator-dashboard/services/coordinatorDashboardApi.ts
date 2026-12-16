import { apiClient } from '@/services/apiClient'
import { dayTime, inSentence, localDay, shortDate, timeOf } from '@/lib/localTime'
import type { ActiveTrip, CoordinatorDashboard, ExpiringQuotation, PaymentStatus, PaymentSummary, WaitingOrder } from '../types'

/*
 * The coordinator's dashboard, built from endpoints the other screens already use (no dashboard endpoint yet):
 * GET /api/orders (open orders), GET /api/trips (in progress), GET /api/trips/attention and
 * GET /api/availability/day (today). Only the fields used here are typed.
 */

/** The orders list's maximum page; the counts are exact, the lists cover the newest 100 open orders. */
const OPEN_ORDERS_PAGE = 100
const ACTIVE_TRIPS_SHOWN = 5
const WAITING_ORDERS_SHOWN = 5
/** A quotation the customer hasn't answered shows up this long before it expires. */
const EXPIRING_WITHIN_MINUTES = 120

// ---- What the API sends ------------------------------------------------------

export interface ApiOpenOrders {
  items: {
    orderNumber: string
    submittedAt: string
    customerName: string
    pickupCity: string
    destinationCity: string
    status: string
    paymentStatus: string
    quotation: { total: number; sentAt: string | null; validUntil: string; viewCount: number } | null
  }[]
  tabCounts: { 'needs-quotation': number }
}

export interface ApiInProgressTrips {
  items: { tripNumber: string; route: string; startedAt: string | null; driver: { name: string } | null }[]
  counts: { inProgress: number }
}

export interface ApiAttention {
  attention: { kind: string }[]
}

interface ApiBooking {
  start: string
  end: string
}

export interface ApiToday {
  vehicles: { vehicleType: string; status: string; bookings: ApiBooking[] }[]
  drivers: { licenceClass: string; licenceValid: boolean; bookings: ApiBooking[] }[]
}

// ---- Mapping -----------------------------------------------------------------

const vehicleTypeLabels: Record<string, string> = { 'light-5': 'Light 5 t', 'heavy-9': 'Heavy 9 t', 'heavy-14': 'Heavy 14 t' }
const licenceGroups: Record<string, string> = {
  light: 'Light licence',
  'light-lorry': 'Light lorry licence',
  heavy: 'Heavy licence',
  'heavy-trailer': 'Heavy licence',
}

const busyAt = (bookings: ApiBooking[], now: number) =>
  bookings.some((b) => Date.parse(b.start) <= now && now < Date.parse(b.end))

/** Counts per label, in the order the labels first appear, leaving out zeros. */
function breakdown(labels: string[]) {
  const counts = new Map<string, number>()
  for (const label of labels) counts.set(label, (counts.get(label) ?? 0) + 1)
  return [...counts].map(([label, count]) => ({ label, count }))
}

/** "09:20" today, "15 Dec 09:20" another day. */
function startedLabel(iso: string, now: Date) {
  return localDay(iso) === localDay(now) ? timeOf(iso) : `${shortDate(iso)} ${timeOf(iso)}`
}

const paymentStatuses: PaymentStatus[] = ['paid', 'awaiting-payment', 'payment-failed']

export function toDashboard(
  orders: ApiOpenOrders,
  trips: ApiInProgressTrips,
  attention: ApiAttention,
  today: ApiToday,
  now = new Date(),
): CoordinatorDashboard {
  const nowMs = now.getTime()
  const route = (o: ApiOpenOrders['items'][number]) => `${o.pickupCity} → ${o.destinationCity}`

  const toQuote = orders.items.filter((o) => o.status === 'pending-review')
  const oldest = Math.min(...toQuote.map((o) => Date.parse(o.submittedAt)))
  const oldestOrderWaitingHours = toQuote.length ? Math.max(1, Math.floor((nowMs - oldest) / 3_600_000)) : 0

  const expiringQuotations: ExpiringQuotation[] = orders.items
    .filter((o) => o.status === 'quoted' && o.quotation)
    .map((o) => ({ order: o, minutesLeft: Math.floor((Date.parse(o.quotation!.validUntil) - nowMs) / 60_000) }))
    .filter(({ minutesLeft }) => minutesLeft > 0 && minutesLeft <= EXPIRING_WITHIN_MINUTES)
    .sort((a, b) => a.minutesLeft - b.minutesLeft)
    .map(({ order, minutesLeft }) => ({
      orderId: order.orderNumber,
      sentLabel: order.quotation!.sentAt ? `Sent ${inSentence(dayTime(order.quotation!.sentAt))}` : 'Sent',
      customerName: order.customerName,
      route: route(order),
      amount: order.quotation!.total,
      timesOpened: order.quotation!.viewCount,
      expiresInMinutes: minutesLeft,
    }))

  // Newest first, as the API lists them: orders that need the coordinator's next step.
  const waitingOrders: WaitingOrder[] = orders.items
    .flatMap((o): WaitingOrder[] => {
      const status =
        o.status === 'pending-review' || o.status === 'quoted'
          ? o.status
          : o.status === 'accepted' && o.paymentStatus === 'paid'
            ? 'paid'
            : null
      return status
        ? [{ orderId: o.orderNumber, receivedLabel: dayTime(o.submittedAt), customerName: o.customerName, route: route(o), status }]
        : []
    })
    .slice(0, WAITING_ORDERS_SHOWN)

  const payments: PaymentSummary[] = paymentStatuses
    .map((status) => {
      const matching = orders.items.filter((o) => o.paymentStatus === status)
      return { status, orderCount: matching.length, amount: matching.reduce((sum, o) => sum + (o.quotation?.total ?? 0), 0) }
    })
    .filter((p) => p.orderCount > 0)

  const activeTrips: ActiveTrip[] = trips.items
    .filter((t) => t.startedAt)
    .sort((a, b) => Date.parse(b.startedAt!) - Date.parse(a.startedAt!))
    .slice(0, ACTIVE_TRIPS_SHOWN)
    .map((t) => ({
      tripId: t.tripNumber,
      route: t.route,
      startedAt: startedLabel(t.startedAt!, now),
      driverName: t.driver?.name ?? 'No driver',
    }))

  const freeVehicles = today.vehicles.filter((v) => v.status === 'available' && !busyAt(v.bookings, nowMs))
  const freeDrivers = today.drivers.filter((d) => d.licenceValid && !busyAt(d.bookings, nowMs))

  return {
    ordersToQuote: orders.tabCounts['needs-quotation'],
    oldestOrderWaitingHours,
    tripsInProgress: trips.counts.inProgress,
    tripsNotStartedOnTime: attention.attention.filter((a) => a.kind === 'not-started').length,
    vehicles: {
      free: freeVehicles.length,
      total: today.vehicles.length,
      inMaintenance: today.vehicles.filter((v) => v.status === 'under-maintenance' || v.status === 'out-of-service').length,
      breakdown: breakdown(freeVehicles.map((v) => vehicleTypeLabels[v.vehicleType] ?? v.vehicleType)),
    },
    drivers: {
      free: freeDrivers.length,
      total: today.drivers.length,
      breakdown: breakdown(freeDrivers.map((d) => licenceGroups[d.licenceClass] ?? d.licenceClass)),
    },
    expiringQuotations,
    waitingOrders,
    activeTrips,
    payments,
    // Reports aren't built yet.
    report: null,
  }
}

/** Everything on the coordinator's dashboard, as of now. */
export async function getCoordinatorDashboard(): Promise<CoordinatorDashboard> {
  const [orders, trips, attention, today] = await Promise.all([
    apiClient.get<ApiOpenOrders>('/orders', { params: { tab: 'all-open', pageSize: OPEN_ORDERS_PAGE } }),
    apiClient.get<ApiInProgressTrips>('/trips', { params: { status: 'in-progress', pageSize: 100 } }),
    apiClient.get<ApiAttention>('/trips/attention'),
    apiClient.get<ApiToday>('/availability/day', { params: { date: localDay(new Date()) } }),
  ])
  return toDashboard(orders.data, trips.data, attention.data, today.data)
}
