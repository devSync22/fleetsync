import { dayTime, shortDate, shortDateTime, timeOf, localDay } from '@/lib/localTime'
import { placedLabel, weightLabel } from '@/lib/format'
import { formatLKR } from '@/lib/utils'
import { fullAddress, handlingText, parseNumber } from '../newOrderFormat'
import { normalizeSriLankanPhone } from '../newOrderValidation'
import type {
  CustomerOrderDetail,
  CustomerOrderRow,
  CustomerOrderStatus,
  CustomerOrderTrip,
  HandlingFlag,
  MyOrdersResult,
  MyOrdersTab,
  NewOrderDraft,
  NewOrderErrors,
  NewOrderField,
  OrderPayment,
  OrderProgressState,
  OrderProgressStep,
  OrderProgressStepId,
  OrderStop,
  OrderUpdate,
  OrderUpdateTone,
  PackingType,
} from '../types'

/*
 * The customer order API (/api/customer/orders, orders-module-plan.md "As built (customer slice 1)") sends ISO
 * dates, numbers and enum values. This file turns them into the labels the customer components already show, in
 * Sri Lankan time, and turns the New order wizard's form values into the API request. Pure functions, unit-tested.
 */

// ---- What the API sends ------------------------------------------------------

export type ApiPaymentStatus = 'not-due' | 'awaiting-payment' | 'paid' | 'payment-failed' | 'refunded' | 'no-payment'

export type ApiEventType =
  | 'submitted'
  | 'quotation-sent'
  | 'quotation-opened'
  | 'quotation-accepted'
  | 'payment-received'
  | 'payment-failed'
  | 'quotation-declined'
  | 'quotation-expired'
  | 'trip-scheduled'
  | 'trip-started'
  | 'delivered'
  | 'cancelled'
  | 'refund-pending'

export interface ApiCustomerOrderListItem {
  orderNumber: string
  createdAt: string
  pickupCity: string
  destinationCity: string
  pickupAt: string
  /** What is carried, "Ceramic tiles". */
  cargoType: string
  packing: PackingType
  weightKg: number
  unitsCount: number
  status: CustomerOrderStatus
  paymentStatus: ApiPaymentStatus
  amount: number | null
}

export interface ApiCustomerOrderList {
  items: ApiCustomerOrderListItem[]
  page: number
  pageSize: number
  totalCount: number
  tabCounts: Record<MyOrdersTab, number>
}

export interface ApiLocation {
  address: string
  city: string
  contactName: string | null
  contactPhone: string | null
}

interface ApiEvent {
  type: ApiEventType
  title: string
  detail: string | null
  occurredAt: string
  tone: string
}

export interface ApiCustomerOrderDetail {
  orderNumber: string
  status: CustomerOrderStatus
  paymentStatus: ApiPaymentStatus
  createdAt: string
  customer: { companyName: string; contactName: string; contactPhone: string | null; contactEmail: string }
  pickup: ApiLocation
  pickupAt: string
  destination: ApiLocation
  deliverBy: string | null
  cargo: {
    cargoType: string
    packing: PackingType
    description: string
    weightKg: number
    unitsCount: number
    unitsDetail: string | null
    handling: HandlingFlag[]
    note: string | null
  }
  amount: number | null
  quotation: { quotationNumber: string; status: string; total: number; validUntil: string } | null
  tripNumber: string | null
  closedAt: string | null
  history: ApiEvent[]
}

/** POST /api/customer/orders. */
export interface ApiPlaceOrderRequest {
  pickup: ApiLocation
  pickupAt: string | null
  destination: ApiLocation
  deliverBy: string | null
  cargo: {
    cargoType: string
    packing: string
    weightKg: number
    unitsCount: number
    unitsDetail: string | null
    description: string | null
    handling: HandlingFlag[]
    note: string | null
  }
}

export interface ApiPlacedOrder {
  orderNumber: string
  status: CustomerOrderStatus
  createdAt: string
}

// ---- Shared labels -----------------------------------------------------------

/** The units column of the cargo card, by packing. */
export const unitsLabels: Record<PackingType, string> = { pallets: 'Pallets', cartons: 'Cartons', bags: 'Bags', 'loose-items': 'Items' }

// ---- My orders ---------------------------------------------------------------

export function toOrderRow(item: ApiCustomerOrderListItem): CustomerOrderRow {
  return {
    orderId: item.orderNumber,
    placedLabel: placedLabel(item.createdAt),
    route: `${item.pickupCity} → ${item.destinationCity}`,
    cargo: `${item.cargoType} · ${weightLabel(item.weightKg)}`,
    pickupLabel: dayTime(item.pickupAt),
    amount: item.amount,
    status: item.status,
  }
}

export function toMyOrdersResult(list: ApiCustomerOrderList): MyOrdersResult {
  return {
    items: list.items.map(toOrderRow),
    total: list.totalCount,
    page: list.page,
    pageCount: Math.max(1, Math.ceil(list.totalCount / list.pageSize)),
    tabCounts: list.tabCounts,
  }
}

// ---- Order details -----------------------------------------------------------

/** "Dilini Perera · 077 214 5590"; "—" stands in for a missing phone. */
function contactLabel(location: ApiLocation) {
  return location.contactName ? `${location.contactName} · ${location.contactPhone || '—'}` : undefined
}

export function toStop(location: ApiLocation, when: string): OrderStop {
  return { address: fullAddress(location.address, location.city), when, contact: contactLabel(location) }
}

/** "Before 15:00" on the pickup day, "23 Oct, before 15:00" on a later day, "—" without a deadline. */
export function deliverByLabel(pickupAt: string, deliverBy: string | null) {
  if (!deliverBy) return '—'
  return localDay(deliverBy) === localDay(pickupAt)
    ? `Before ${timeOf(deliverBy)}`
    : `${shortDate(deliverBy)}, before ${timeOf(deliverBy)}`
}

/** The newest event of a type (the history is oldest first). */
function lastEvent(order: ApiCustomerOrderDetail, type: ApiEventType) {
  return order.history.findLast((event) => event.type === type)
}

const STEPS: { id: OrderProgressStepId; label: string }[] = [
  { id: 'submitted', label: 'Submitted' },
  { id: 'quoted', label: 'Quoted' },
  { id: 'paid', label: 'Paid' },
  { id: 'trip-scheduled', label: 'Trip scheduled' },
  { id: 'in-progress', label: 'In progress' },
  { id: 'completed', label: 'Completed' },
]

/** Steps before `at` are done; step `at` gets `atState`; later ones are upcoming. Missing captions show "—". */
function steps(captions: string[], at: number, atState: OrderProgressState): OrderProgressStep[] {
  return STEPS.map((step, i) => ({
    ...step,
    state: i < at ? 'done' : i === at ? atState : 'upcoming',
    caption: captions[i] ?? '—',
  }))
}

/** The six-step stepper, with the captions the Figma frames use ("Awaiting quote", "Starts 22 Oct, 07:00"…). */
export function toProgress(order: ApiCustomerOrderDetail): OrderProgressStep[] {
  const at = (type: ApiEventType) => {
    const event = lastEvent(order, type)
    return event ? dayTime(event.occurredAt) : '—'
  }
  const placed = dayTime(order.createdAt)
  const quoted = order.amount !== null ? formatLKR(order.amount) : 'Awaiting quote'
  const paid = lastEvent(order, 'payment-received')
  const closedOn = (type: ApiEventType) => shortDate(lastEvent(order, type)?.occurredAt ?? order.closedAt ?? order.createdAt)

  switch (order.status) {
    case 'pending-review':
      return steps([placed, 'Awaiting quote'], 1, 'current')
    case 'quoted':
      return steps([placed, quoted, 'Awaiting your reply'], 2, 'current')
    case 'accepted':
      return paid
        ? steps([placed, quoted, dayTime(paid.occurredAt), 'Being scheduled'], 3, 'current')
        : steps([placed, quoted, 'Awaiting payment'], 2, 'current')
    case 'trip-scheduled':
      return steps([placed, quoted, at('payment-received'), at('trip-scheduled'), `Starts ${shortDateTime(order.pickupAt)}`], 4, 'upcoming')
    case 'in-progress':
      return steps([placed, quoted, at('payment-received'), at('trip-scheduled'), at('trip-started')], 4, 'current')
    case 'completed':
      return steps([placed, quoted, at('payment-received'), at('trip-scheduled'), at('trip-started'), at('delivered')], 5, 'done')
    case 'declined':
      return steps([placed, `Declined ${closedOn('quotation-declined')}`], 1, 'stopped')
    case 'quotation-expired':
      return steps([placed, `Expired ${closedOn('quotation-expired')}`], 1, 'stopped')
    case 'cancelled':
      return paid
        ? steps([placed, quoted, dayTime(paid.occurredAt), `Cancelled ${closedOn('cancelled')}`], 3, 'stopped')
        : steps([placed, quoted, `Cancelled ${closedOn('cancelled')}`], 2, 'stopped')
  }
}

/** The trip as far as the API knows it: its number (vehicle and driver come later from the Trips module). */
function toTrip(order: ApiCustomerOrderDetail): CustomerOrderTrip | null {
  if (!order.tripNumber) return null
  const status: CustomerOrderTrip['status'] =
    order.status === 'in-progress'
      ? 'in-progress'
      : order.status === 'completed'
        ? 'completed'
        : order.status === 'cancelled'
          ? 'trip-cancelled'
          : 'scheduled'
  const started = lastEvent(order, 'trip-started')
  return { tripId: order.tripNumber, status, vehicle: null, driver: null, window: null, started: started ? timeOf(started.occurredAt) : null }
}

/** What each history entry says to the customer, in the wording of the Figma frames. Null hides the entry. */
function toUpdate(event: ApiEvent, order: ApiCustomerOrderDetail): OrderUpdate | null {
  const amount = order.amount !== null ? formatLKR(order.amount) : ''
  const entry = (title: string, detail: string, tone: OrderUpdateTone): OrderUpdate => ({
    title,
    detail,
    when: dayTime(event.occurredAt),
    tone,
  })

  switch (event.type) {
    case 'submitted':
      return entry('Order submitted', `By ${order.customer.contactName}`, 'neutral')
    case 'quotation-sent':
      return entry('Fare quotation received', amount, 'accent')
    case 'quotation-opened':
      // The customer's own visit; it means something to the coordinator, not to them.
      return null
    case 'quotation-accepted':
      return entry('Fare quotation accepted', amount, 'success')
    case 'payment-received':
      return entry('Payment received', amount ? `${amount} · online` : 'Online', 'success')
    case 'payment-failed':
      return entry('Card payment failed', 'Your card payment didn’t go through. You can try again.', 'danger')
    case 'quotation-declined':
      return entry('You declined the quotation', event.detail || amount, 'neutral')
    case 'quotation-expired':
      return entry('Quotation expired', 'It was not accepted before it expired', 'neutral')
    case 'trip-scheduled':
      return entry('Trip scheduled', 'Vehicle and driver assigned by the coordinator', 'accent')
    case 'trip-started':
      return entry('The driver started the trip', event.detail ?? '', 'info')
    case 'delivered':
      return entry('Order delivered', event.detail ?? '', 'success')
    case 'cancelled':
      return entry('Order cancelled', event.detail ?? '', 'danger')
    case 'refund-pending':
      return entry('Refund being processed', amount ? `${amount} back to your card` : 'Back to your card', 'pending')
    default:
      return null
  }
}

/** Updates timeline, newest first. */
export function toUpdates(order: ApiCustomerOrderDetail): OrderUpdate[] {
  return order.history
    .map((event) => toUpdate(event, order))
    .filter((update): update is OrderUpdate => update !== null)
    .reverse()
}

/**
 * The payment card. The API knows the payment status and the amount only; how and when it was paid come from the
 * history. Method, reference and invoice aren't sent yet, so the card leaves them out. A failed payment can be
 * retried, so it shows like one that is still due.
 */
function toPayment(order: ApiCustomerOrderDetail): OrderPayment | null {
  if (order.amount === null) return null
  const paid = lastEvent(order, 'payment-received')
  const base = { quotationAmount: order.amount, method: null, reference: null }
  switch (order.paymentStatus) {
    case 'awaiting-payment':
    case 'payment-failed':
      return { ...base, paidOn: null, status: 'awaiting-payment' }
    case 'paid':
    case 'refunded':
      return { ...base, paidOn: paid ? dayTime(paid.occurredAt) : null, status: order.paymentStatus }
    default:
      return null
  }
}

export function toOrderDetail(order: ApiCustomerOrderDetail): CustomerOrderDetail {
  return {
    orderId: order.orderNumber,
    status: order.status,
    placedLabel: dayTime(order.createdAt),
    route: `${order.pickup.city} → ${order.destination.city}`,
    cargoSummary: `${weightLabel(order.cargo.weightKg)} ${order.cargo.cargoType.toLowerCase()}`,
    amount: order.amount,
    progress: toProgress(order),
    trip: toTrip(order),
    updates: toUpdates(order),
    pickup: toStop(order.pickup, dayTime(order.pickupAt)),
    destination: toStop(order.destination, deliverByLabel(order.pickupAt, order.deliverBy)),
    cargo: {
      type: order.cargo.cargoType,
      weightKg: order.cargo.weightKg,
      unitsLabel: unitsLabels[order.cargo.packing],
      unitsCount: order.cargo.unitsCount,
      handling: order.cargo.handling.length ? handlingText(order.cargo.handling) : '—',
    },
    payment: toPayment(order),
  }
}

// ---- New order -----------------------------------------------------------------

/**
 * A wizard date ("2026-12-20") and time ("08:00") in Sri Lankan time (UTC+05:30, no daylight saving) → ISO UTC.
 * Null when either is missing or invalid; the API then answers with a field error.
 */
export function colomboToIso(date: string, time: string): string | null {
  const parsed = new Date(`${date}T${time}:00+05:30`)
  return Number.isNaN(parsed.getTime()) ? null : parsed.toISOString()
}

const blank = (value: string) => value.trim() || null

/** "+94 77 123 4567" → "0771234567", the form the API saves; anything else as typed (the API answers 400). */
const phoneForApi = (value: string) => normalizeSriLankanPhone(value) ?? value.trim()

/**
 * Field names, API ↔ wizard (types.ts), where they differ; nothing is renamed, these maps keep them in step:
 *   destination.contactName ↔ destination.receiverName   destination.contactPhone ↔ destination.receiverPhone
 *   cargo.unitsCount        ↔ cargo.quantity             cargo.unitsDetail        ↔ cargo.unitSize
 *   cargo.note              ↔ cargo.noteForCoordinator
 * toPlaceOrderRequest writes the API names; wizardFields maps the API's 400 errors back to the wizard's fields.
 */

/**
 * The wizard's form values as the API request. A deliver-by time without a date means the pickup day; a date
 * without a time means the end of that day (the same rules as the wizard's validation).
 */
export function toPlaceOrderRequest(draft: NewOrderDraft): ApiPlaceOrderRequest {
  const { pickup, destination, cargo } = draft
  const hasDeadline = Boolean(destination.deliverByDate || destination.deliverByTime)
  return {
    pickup: {
      address: pickup.address.trim(),
      city: pickup.city.trim(),
      contactName: pickup.contactName.trim(),
      contactPhone: phoneForApi(pickup.contactPhone),
    },
    pickupAt: colomboToIso(pickup.date, pickup.time),
    destination: {
      address: destination.address.trim(),
      city: destination.city.trim(),
      contactName: destination.receiverName.trim(),
      contactPhone: phoneForApi(destination.receiverPhone),
    },
    deliverBy: hasDeadline
      ? colomboToIso(destination.deliverByDate || pickup.date, destination.deliverByTime || '23:59')
      : null,
    cargo: {
      cargoType: cargo.cargoType.trim(),
      packing: cargo.packing,
      weightKg: parseNumber(cargo.weightKg),
      unitsCount: parseNumber(cargo.quantity),
      unitsDetail: blank(cargo.unitSize),
      description: blank(cargo.description),
      handling: cargo.handling,
      note: blank(cargo.noteForCoordinator),
    },
  }
}

/** API field (camelCase path) → the wizard field that shows its error. */
const wizardFields: Record<string, NewOrderField> = {
  pickup: 'pickup.address',
  'pickup.address': 'pickup.address',
  'pickup.city': 'pickup.city',
  'pickup.contactName': 'pickup.contactName',
  'pickup.contactPhone': 'pickup.contactPhone',
  pickupAt: 'pickup.time',
  destination: 'destination.address',
  'destination.address': 'destination.address',
  'destination.city': 'destination.city',
  'destination.contactName': 'destination.receiverName',
  'destination.contactPhone': 'destination.receiverPhone',
  deliverBy: 'destination.deliverByDate',
  cargo: 'cargo.cargoType',
  'cargo.cargoType': 'cargo.cargoType',
  'cargo.packing': 'cargo.packing',
  'cargo.weightKg': 'cargo.weightKg',
  'cargo.unitsCount': 'cargo.quantity',
  'cargo.unitsDetail': 'cargo.unitSize',
  'cargo.description': 'cargo.description',
  'cargo.note': 'cargo.noteForCoordinator',
}

/**
 * The API's 400 field errors on the wizard's fields. Errors without a matching field (e.g. "cargo.handling[1]")
 * come back in `other`, for the general error message.
 */
export function toWizardErrors(fieldErrors: Record<string, string[]>): { fields: NewOrderErrors; other: string[] } {
  const fields: NewOrderErrors = {}
  const other: string[] = []
  for (const [key, messages] of Object.entries(fieldErrors)) {
    const field = wizardFields[key]
    if (field && !fields[field]) fields[field] = messages[0]
    else if (!field) other.push(...messages)
  }
  return { fields, other }
}
