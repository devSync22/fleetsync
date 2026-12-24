import { dayLabel, dayTime, localDay, shortDate, shortDateTime, timeOf } from '@/lib/localTime'
import { formatLKR } from '@/lib/utils'
import type { ActiveTrip, CustomerDashboard, DashboardOrderRow, DashboardOrderStatus, QuotationBannerData, RecentPayment } from '../types'

/*
 * GET /api/customer/dashboard (docs/design/orders-module-plan.md "As built (customer slice 3)") sends raw values;
 * this file writes the labels and captions the dashboard shows. Every date is shown in Sri Lankan time.
 */

/* ───────────── API shape ───────────── */

export interface ApiCustomerDashboard {
  customer: { fullName: string; companyName: string }
  kpis: {
    openOrders: number
    quotationsToReview: number
    tripsInProgress: number
    completedThisMonth: number
    completedThisMonthUnpaid: number
  }
  soonestQuotation: {
    orderNumber: string
    quotationNumber: string
    pickupCity: string
    destinationCity: string
    total: number
    validUntil: string
  } | null
  latestOrders: {
    orderNumber: string
    createdAt: string
    pickupCity: string
    destinationCity: string
    cargoType: string
    weightKg: number
    status: DashboardOrderStatus
  }[]
  activeTrip: {
    orderNumber: string
    tripNumber: string | null
    pickupCity: string
    destinationCity: string
    assignedAt: string | null
    startedAt: string | null
    completedAt: string | null
    vehiclePlate: string | null
    driverName: string | null
    plannedStart: string | null
    plannedEnd: string | null
  } | null
  recentPayments: { orderNumber: string; paidAt: string; amount: number; invoiceId: string | null }[]
}

/* ───────────── Labels ───────────── */

const route = (from: string, to: string) => `${from} → ${to}`

const weightFormat = new Intl.NumberFormat('en-LK', { maximumFractionDigits: 1 })

/** 8000 → "8 t", 6200 → "6.2 t", 800 → "800 kg" (as My orders). */
const weightLabel = (kg: number) => (kg >= 1000 ? `${weightFormat.format(kg / 1000)} t` : `${weightFormat.format(kg)} kg`)

/** "8 t · tiles" */
export const cargoSummary = (cargoType: string, weightKg: number) => `${weightLabel(weightKg)} · ${cargoType.toLowerCase()}`

/** "Today, 09:12" / "Yesterday, 16:40" for recent orders, "17 Oct" for older ones (as My orders). */
export function placedLabel(createdAt: string) {
  const day = dayLabel(createdAt)
  return day === 'Today' || day === 'Yesterday' ? `${day}, ${timeOf(createdAt)}` : shortDate(createdAt)
}

/** "08:00 – 13:00" today, "23 Oct, 08:00 – 13:00" another day, both dates when it crosses midnight; null if unknown. */
export function tripWindow(start: string | null, end: string | null, now = new Date()): string | null {
  if (!start || !end) return null
  const sameDay = localDay(start) === localDay(end)
  if (!sameDay) return `${shortDateTime(start)} – ${shortDateTime(end)}`
  const times = `${timeOf(start)} – ${timeOf(end)}`
  return localDay(start) === localDay(now) ? times : `${shortDate(start)}, ${times}`
}

/** "Dilini" from "Dilini Perera". */
export const firstName = (fullName: string) => fullName.trim().split(/\s+/)[0] || fullName

/* ───────────── Mapping ───────────── */

function toActiveTrip(trip: NonNullable<ApiCustomerDashboard['activeTrip']>, now: Date): ActiveTrip {
  const step = (label: string, at: string | null) => ({ label, timeLabel: at ? dayTime(at) : 'Not yet', done: at !== null })
  return {
    orderId: trip.orderNumber,
    tripId: trip.tripNumber,
    steps: [step('Assigned', trip.assignedAt), step('Started by the driver', trip.startedAt), step('Completed', trip.completedAt)],
    route: route(trip.pickupCity, trip.destinationCity),
    vehicle: trip.vehiclePlate,
    driver: trip.driverName,
    tripWindow: tripWindow(trip.plannedStart, trip.plannedEnd, now),
  }
}

function tripsCaption(trip: ApiCustomerDashboard['activeTrip']) {
  if (!trip) return 'No trip on the road'
  const name = trip.tripNumber ?? trip.orderNumber
  return trip.startedAt ? `${name} started ${timeOf(trip.startedAt)}` : name
}

function completedCaption(completed: number, unpaid: number) {
  if (completed === 0) return 'None yet this month'
  return unpaid === 0 ? 'All paid' : `${unpaid} awaiting payment`
}

export function toCustomerDashboard(api: ApiCustomerDashboard, now = new Date()): CustomerDashboard {
  const { kpis, soonestQuotation: soonest } = api

  const quotationBanner: QuotationBannerData | null = soonest
    ? {
        orderId: soonest.orderNumber,
        route: route(soonest.pickupCity, soonest.destinationCity),
        amount: soonest.total,
        validUntilLabel: shortDateTime(soonest.validUntil),
      }
    : null

  const latestOrders: DashboardOrderRow[] = api.latestOrders.map((order) => ({
    orderId: order.orderNumber,
    dateLabel: placedLabel(order.createdAt),
    route: route(order.pickupCity, order.destinationCity),
    cargoSummary: cargoSummary(order.cargoType, order.weightKg),
    status: order.status,
  }))

  const recentPayments: RecentPayment[] = api.recentPayments.map((payment) => ({
    orderId: payment.orderNumber,
    paidLabel: `Paid ${shortDate(payment.paidAt)}`,
    amount: payment.amount,
    invoiceId: payment.invoiceId,
  }))

  return {
    greetingName: firstName(api.customer.fullName),
    companyName: api.customer.companyName,
    kpis: {
      openOrders: { value: kpis.openOrders, caption: 'Not yet completed' },
      quotationsToReview: {
        value: kpis.quotationsToReview,
        caption: soonest ? `${soonest.orderNumber} · ${formatLKR(soonest.total)}` : 'Nothing to review',
      },
      tripsInProgress: { value: kpis.tripsInProgress, caption: tripsCaption(api.activeTrip) },
      completedThisMonth: {
        value: kpis.completedThisMonth,
        caption: completedCaption(kpis.completedThisMonth, kpis.completedThisMonthUnpaid),
      },
    },
    quotationBanner,
    latestOrders,
    activeTrip: api.activeTrip ? toActiveTrip(api.activeTrip, now) : null,
    recentPayments,
  }
}
