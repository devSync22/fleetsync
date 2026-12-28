import { dayLabel, dayTime, inSentence, longDateTime, shortDateTime, timeOf } from '@/lib/localTime'
import type { ApiError } from '@/services/apiClient'
import type {
  CustomerOrderStatus,
  CustomerQuotation,
  HandlingFlag,
  PackingType,
  QuotationListResult,
  QuotationListRow,
  QuotationListTab,
  QuotationStatus,
} from '../types'
import { handlingText } from '../newOrderFormat'
import { deliverByLabel, toStop, unitsLabels, type ApiLocation, type ApiPaymentStatus } from './customerOrdersMapping'

/*
 * The customer quotation API (orders-module-plan.md "As built (customer slice 2)"):
 *   GET  /api/customer/quotations?tab=&page=&pageSize=
 *   GET  /api/customer/orders/{orderNumber}/quotation
 *   POST /api/customer/orders/{orderNumber}/quotation/accept | decline { reason }
 * It sends ISO dates, numbers and enum values; this file turns them into the labels the Quotations list and the
 * Fare quotation page already show, in Sri Lankan time. Pure functions, unit-tested.
 */

// ---- What the API sends ------------------------------------------------------

/** The API's quotation status; "sent" is what the pages call "awaiting". Past-due ones already come as "expired". */
export type ApiQuotationStatus = 'draft' | 'sent' | 'accepted' | 'declined' | 'expired' | 'superseded'

export type ApiVehicleType = 'light-5' | 'heavy-9' | 'heavy-14'

export interface ApiQuotationLine {
  kind: string
  label: string
  detail: string | null
  amount: number
}

export interface ApiCustomerQuotation {
  orderNumber: string
  quotationNumber: string
  status: ApiQuotationStatus
  vehicleType: ApiVehicleType
  lines: ApiQuotationLine[]
  total: number
  validUntil: string
  messageToCustomer: string | null
  sentAt: string | null
  /** Null when the coordinator's account can't be found. */
  sentBy: { name: string; role: string } | null
  respondedAt: string | null
  declineReason: string | null
  orderStatus: CustomerOrderStatus
  paymentStatus: ApiPaymentStatus
  order: {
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
  }
}

export interface ApiCustomerQuotationListItem {
  orderNumber: string
  quotationNumber: string
  pickupCity: string
  destinationCity: string
  sentAt: string | null
  validUntil: string
  total: number
  status: ApiQuotationStatus
  paymentStatus: ApiPaymentStatus
}

export interface ApiCustomerQuotationList {
  items: ApiCustomerQuotationListItem[]
  page: number
  pageSize: number
  totalCount: number
  tabCounts: Record<QuotationListTab, number>
  soonestAwaiting: { orderNumber: string; validUntil: string } | null
}

// ---- Labels ------------------------------------------------------------------

/** Same wording as the coordinator's vehicle classes (features/orders/fareRates.ts). */
const vehicleLabels: Record<ApiVehicleType, string> = {
  'light-5': 'Light truck · up to 5 t',
  'heavy-9': 'Heavy truck · up to 9 t',
  'heavy-14': 'Heavy truck · up to 14 t',
}

export function vehicleLabel(vehicleType: string): string {
  return vehicleLabels[vehicleType as ApiVehicleType] ?? vehicleType
}

/** The API's status as the pages name it: "sent" → "awaiting". Drafts and superseded ones never reach the customer. */
export function toQuotationStatus(status: ApiQuotationStatus): QuotationStatus {
  switch (status) {
    case 'accepted':
    case 'declined':
    case 'expired':
      return status
    case 'sent':
      return 'awaiting'
    default:
      return 'expired'
  }
}

/** "today at 11:20", "yesterday at 16:40" or "17 Oct at 09:30" (inside "Sent by …, · today at 11:20"). */
export function sentAtLabel(sentAt: string | null): string {
  return sentAt ? inSentence(`${dayLabel(sentAt)} at ${timeOf(sentAt)}`) : '—'
}

const weekdayFormat = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Colombo', weekday: 'short' })

/** "Mon, 20 Oct 2026 at 18:00" (the Fare quotation page's validity line). */
export function validUntilLabel(validUntil: string): string {
  return `${weekdayFormat.format(new Date(validUntil))}, ${longDateTime(validUntil).replace(/, (\d\d:\d\d)$/, ' at $1')}`
}

/** True while an accepted quotation still has to be paid ("Go to payment"). */
function paymentDue(orderStatus: CustomerOrderStatus, paymentStatus: ApiPaymentStatus) {
  return orderStatus === 'accepted' && (paymentStatus === 'awaiting-payment' || paymentStatus === 'payment-failed')
}

// ---- Fare quotation page -----------------------------------------------------

export function toCustomerQuotation(quotation: ApiCustomerQuotation): CustomerQuotation {
  const { order } = quotation
  const sent = sentAtLabel(quotation.sentAt)
  const senderName = quotation.sentBy?.name ?? null
  const messageTime = quotation.sentAt ? inSentence(dayTime(quotation.sentAt)) : null

  return {
    orderId: quotation.orderNumber,
    status: toQuotationStatus(quotation.status),
    sentBy: senderName,
    sentByRole: quotation.sentBy?.role ?? null,
    sentAt: quotation.sentAt ?? '',
    sentAtLabel: sent,
    validUntil: quotation.validUntil,
    validUntilLabel: validUntilLabel(quotation.validUntil),
    vehicleLabel: vehicleLabel(quotation.vehicleType),
    lines: quotation.lines.map((line) => ({ label: line.label, detail: line.detail ?? '', amount: line.amount })),
    total: quotation.total,
    coordinatorMessage: quotation.messageToCustomer?.trim() ?? '',
    messageMeta: [senderName, messageTime].filter(Boolean).join(' · '),
    order: {
      pickup: toStop(order.pickup, dayTime(order.pickupAt)),
      destination: toStop(order.destination, deliverByLabel(order.pickupAt, order.deliverBy)),
      cargo: {
        type: order.cargo.cargoType,
        weightKg: order.cargo.weightKg,
        unitsLabel: unitsLabels[order.cargo.packing] ?? 'Units',
        unitsCount: order.cargo.unitsCount,
        handling: order.cargo.handling.length ? handlingText(order.cargo.handling) : '—',
      },
    },
    decidedAtLabel: quotation.respondedAt ? dayTime(quotation.respondedAt) : undefined,
    declineReason: quotation.declineReason ?? undefined,
    paymentDue: paymentDue(quotation.orderStatus, quotation.paymentStatus),
  }
}

// ---- Quotations list ---------------------------------------------------------

export function toQuotationRow(item: ApiCustomerQuotationListItem): QuotationListRow {
  return {
    orderId: item.orderNumber,
    route: `${item.pickupCity} → ${item.destinationCity}`,
    sentAtLabel: sentAtLabel(item.sentAt),
    validUntilLabel: shortDateTime(item.validUntil),
    amount: item.total,
    status: toQuotationStatus(item.status),
    paid: item.paymentStatus === 'paid',
  }
}

export function toQuotationListResult(list: ApiCustomerQuotationList): QuotationListResult {
  const soonest = list.soonestAwaiting
  return {
    items: list.items.map(toQuotationRow),
    total: list.totalCount,
    page: list.page,
    pageCount: Math.max(1, Math.ceil(list.totalCount / list.pageSize)),
    tabCounts: list.tabCounts,
    soonestAwaiting: soonest && { orderId: soonest.orderNumber, validUntilLabel: shortDateTime(soonest.validUntil) },
  }
}

// ---- Errors ------------------------------------------------------------------

/**
 * What to tell the customer when accepting or declining fails: clear wording for the two 409s the API answers
 * (expired, already answered); the server's own message for anything else (400 field errors show on the field).
 */
export function quotationErrorMessage(error: ApiError, orderId: string): string {
  switch (error.errorCode) {
    case 'orders.quotation_expired':
      return `This quotation has expired, so it can no longer be accepted or declined. The coordinator will price ${orderId} again and send you a new quotation.`
    case 'orders.quotation_answered': {
      const answered = error.extensions.quotationStatus
      if (answered === 'accepted') return 'You have already accepted this quotation, so it can’t be declined.'
      if (answered === 'declined') {
        return 'You have already declined this quotation, so it can’t be accepted. Ask the coordinator in chat for a new one.'
      }
      return 'This quotation has already been answered, so it can’t be changed.'
    }
    default:
      return error.message
  }
}
