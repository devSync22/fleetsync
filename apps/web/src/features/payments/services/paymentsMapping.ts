import { longDate, longDateTime, shortDate, shortDateTime, timeOf } from '@/lib/localTime'
import { ApiError } from '@/services/apiClient'
import type {
  InvoicePreview,
  PaymentHistoryResult,
  PaymentHistoryRow,
  PaymentHistoryStatus,
  PaymentKpis,
  PaymentResult,
  PaymentStatus,
  PaymentSummary,
} from '../types'

/*
 * The customer Payments API (docs/design/payments-module-plan.md "As built (slice 1)" and "As built (invoices)") and
 * the order's quotation and details (GET /api/customer/orders/{orderNumber}[/quotation]), turned into what the
 * Payment pages show. Every date is shown in
 * Sri Lankan time (@/lib/localTime); amounts are LKR.
 */

/* ───────────── API shapes ───────────── */

export type ApiPaymentStatus = 'pending' | 'succeeded' | 'failed' | 'cancelled' | 'charged-back' | 'expired' | 'refunded'

/** The PayHere checkout payload, signed by the API; handed to `payhere.startPayment` unchanged. */
export interface PayHereCheckout {
  sandbox: boolean
  merchant_id: string
  return_url: string
  cancel_url: string
  notify_url: string
  order_id: string
  items: string
  amount: string
  currency: string
  hash: string
  first_name: string
  last_name: string
  email: string
  phone: string
  address: string
  city: string
  country: string
  custom_1: string
}

/** POST /api/customer/orders/{orderNumber}/payments (201 new attempt, 200 reused). */
export interface ApiCheckout {
  paymentNumber: string
  orderNumber: string
  status: ApiPaymentStatus
  amount: number
  currency: string
  checkout: PayHereCheckout
}

/** GET /api/customer/payments/{paymentNumber} */
export interface ApiPaymentStatusResponse {
  paymentNumber: string
  orderNumber: string
  status: ApiPaymentStatus
  amount: number
  currency: string
  method: string | null
  cardLast4: string | null
  /** PayHere's payment id. */
  reference: string | null
  failureReason: string | null
  createdAt: string
  completedAt: string | null
  quotationValidUntil: string | null
  invoiceNumber: string | null
}

export interface ApiPaymentHistoryItem {
  paymentNumber: string
  orderNumber: string
  createdAt: string
  completedAt: string | null
  pickupCity: string
  destinationCity: string
  amount: number
  status: PaymentHistoryStatus
  reference: string | null
  failureReason: string | null
  invoiceNumber: string | null
}

/** GET /api/customer/payments */
export interface ApiPaymentHistory {
  items: ApiPaymentHistoryItem[]
  page: number
  pageSize: number
  totalCount: number
  kpis: {
    paidThisMonth: { amount: number; count: number }
    lastPayment: { amount: number; orderNumber: string; paidAt: string } | null
    failedThisMonth: number
    paidThisYear: { amount: number; orderCount: number }
  }
}

/** The parts of the customer quotation (GET …/quotation) the Payment page needs. */
export interface ApiQuotationForPayment {
  orderNumber: string
  total: number
  validUntil: string
  orderStatus: string
  paymentStatus: string
  order: {
    pickup: { city: string }
    pickupAt: string
    destination: { city: string }
  }
}

/** The parts of the customer's Order details (GET /api/customer/orders/{orderNumber}) the invoice preview needs. */
export interface ApiOrderForInvoice {
  orderNumber: string
  customer: { companyName: string }
  pickupAt: string
  quotation: { lines: { label: string; detail: string | null; amount: number }[] } | null
}

/* ───────────── Payment page ───────────── */

const weekdayFormat = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Colombo', weekday: 'short' })
const monthFormat = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Colombo', month: 'long' })

/** "Tue, 21 Oct, 08:00" */
const pickupLabel = (iso: string) => `${weekdayFormat.format(new Date(iso))}, ${shortDateTime(iso)}`

/**
 * What to pay, from the order's quotation. Rejects with a 409 ApiError (the same wording as the checkout's 409s)
 * when the order can't be paid now, so the page says so before the customer clicks "Pay".
 */
export function toPaymentSummary(quotation: ApiQuotationForPayment, now = new Date()): PaymentSummary {
  const orderId = quotation.orderNumber
  if (quotation.paymentStatus === 'paid') {
    throw new ApiError(paymentErrorMessage(orderId, 'payments.already_paid'), 409, { errorCode: 'payments.already_paid' })
  }
  const due = quotation.orderStatus === 'accepted' && ['awaiting-payment', 'payment-failed'].includes(quotation.paymentStatus)
  if (!due) {
    throw new ApiError(notPayableMessage(orderId, quotation.orderStatus), 409, { errorCode: 'payments.not_payable' })
  }
  if (new Date(quotation.validUntil) <= now) {
    throw new ApiError(expiredMessage(orderId, quotation.validUntil), 409, { errorCode: 'payments.quotation_expired' })
  }
  return {
    orderId,
    route: `${quotation.order.pickup.city} → ${quotation.order.destination.city}`,
    pickupLabel: pickupLabel(quotation.order.pickupAt),
    quotationAmount: quotation.total,
    total: quotation.total,
    validUntilLabel: shortDateTime(quotation.validUntil),
  }
}

function notPayableMessage(orderId: string, orderStatus: string | undefined) {
  switch (orderStatus) {
    case 'quoted':
      return `Accept the quotation for ${orderId} first. Payment opens once you accept it.`
    case 'pending-review':
      return `There is no quotation for ${orderId} yet, so there is nothing to pay.`
    case 'declined':
      return `You declined the quotation for ${orderId}. Ask the coordinator in chat for a new one.`
    case 'cancelled':
      return `${orderId} was cancelled, so there is nothing to pay.`
    default:
      return `${orderId} can’t be paid right now.`
  }
}

function expiredMessage(orderId: string, validUntil?: string) {
  const when = validUntil ? ` on ${shortDateTime(validUntil)}` : ''
  return `The quotation for ${orderId} expired${when}. The coordinator will send you a new one.`
}

/**
 * The wording for a failed checkout or summary: the API's 409s and 503 get clear sentences, anything else keeps
 * the server's message.
 */
export function paymentErrorMessage(orderId: string, errorCode: string, error?: ApiError): string {
  switch (errorCode) {
    case 'payments.already_paid':
      return `${orderId} is already paid. There is nothing more to pay.`
    case 'payments.not_payable':
      return notPayableMessage(orderId, error?.extensions.orderStatus as string | undefined)
    case 'payments.quotation_expired':
      return expiredMessage(orderId)
    case 'payments.gateway_unavailable':
      return 'Online payment isn’t available right now. No money was taken. Please try again later.'
    case 'orders.not_found':
      return `We couldn’t find order ${orderId} in your account.`
    case 'orders.no_quotation':
      return `There is no quotation for ${orderId} yet, so there is nothing to pay.`
    default:
      return error?.message ?? 'Something went wrong. Please try again.'
  }
}

/* ───────────── Payment result ───────────── */

/** How each API status reads on the result page. */
const resultStatus: Record<ApiPaymentStatus, PaymentStatus> = {
  pending: 'pending',
  succeeded: 'success',
  failed: 'failed',
  cancelled: 'failed',
  expired: 'failed',
  'charged-back': 'failed',
  refunded: 'failed',
}

function resultReason(payment: ApiPaymentStatusResponse): string | null {
  switch (payment.status) {
    case 'failed':
    case 'cancelled':
      return payment.failureReason ?? 'The payment was declined.'
    case 'expired':
      return 'The payment wasn’t completed.'
    case 'charged-back':
    case 'refunded':
      return 'This payment was reversed.'
    default:
      return null
  }
}

export function toPaymentResult(payment: ApiPaymentStatusResponse): PaymentResult {
  const status = resultStatus[payment.status]
  return {
    paymentId: payment.paymentNumber,
    orderId: payment.orderNumber,
    status,
    amount: payment.amount,
    cardLast4: payment.cardLast4,
    reference: status === 'success' ? (payment.reference ?? payment.paymentNumber) : payment.reference,
    dateLabel: longDateTime(payment.completedAt ?? payment.createdAt),
    failureReason: resultReason(payment),
    validUntilLabel: payment.quotationValidUntil ? shortDateTime(payment.quotationValidUntil) : null,
    invoiceId: payment.invoiceNumber,
  }
}

/* ───────────── Payment history ───────────── */

export function toHistoryRow(item: ApiPaymentHistoryItem): PaymentHistoryRow {
  const at = item.completedAt ?? item.createdAt
  return {
    paymentId: item.paymentNumber,
    dateLabel: shortDate(at),
    timeLabel: timeOf(at),
    orderId: item.orderNumber,
    routeOrReason:
      item.status === 'failed' ? (item.failureReason ?? 'Payment failed') : `${item.pickupCity} → ${item.destinationCity}`,
    amount: item.amount,
    reference: item.reference,
    status: item.status,
    invoiceId: item.invoiceNumber,
  }
}

export function toPaymentKpis(kpis: ApiPaymentHistory['kpis'], now = new Date()): PaymentKpis {
  return {
    monthLabel: monthFormat.format(now),
    paidThisMonth: kpis.paidThisMonth,
    lastPayment: kpis.lastPayment
      ? { amount: kpis.lastPayment.amount, orderId: kpis.lastPayment.orderNumber, dateLabel: shortDate(kpis.lastPayment.paidAt) }
      : null,
    failedThisMonth: kpis.failedThisMonth,
    paidThisYear: kpis.paidThisYear,
  }
}

export function toPaymentHistoryResult(history: ApiPaymentHistory, now = new Date()): PaymentHistoryResult {
  const items = history.items.map(toHistoryRow)
  return {
    items,
    total: history.totalCount,
    page: history.page,
    pageCount: Math.max(1, Math.ceil(history.totalCount / history.pageSize)),
    kpis: toPaymentKpis(history.kpis, now),
    defaultInvoiceId: items.find((row) => row.status === 'paid' && row.invoiceId)?.invoiceId ?? null,
  }
}

/* ───────────── Invoices ───────────── */

/** "Invoice_INV-2026-000001.pdf", the name the API gives the PDF. */
export const invoiceFileName = (invoiceNumber: string) => `Invoice_${invoiceNumber}.pdf`

/** A failed invoice download, in words the customer understands. */
export function invoiceDownloadError(invoiceNumber: string, error: ApiError): ApiError {
  if (error.status === 404) {
    return new ApiError(`We couldn’t find invoice ${invoiceNumber} in your account.`, 404, error.extensions)
  }
  return error
}

/**
 * The invoice preview, from the payment (its invoice number, date, amount, card and our payment number) and the order
 * (the company billed, the pickup date and the quotation lines): the same facts as the PDF.
 */
export function toInvoicePreview(
  payment: ApiPaymentStatusResponse,
  order: ApiOrderForInvoice,
  status: InvoicePreview['status'],
): InvoicePreview {
  return {
    invoiceNumber: payment.invoiceNumber ?? '',
    issuedLabel: longDate(payment.completedAt ?? payment.createdAt),
    billedTo: order.customer.companyName,
    orderId: payment.orderNumber,
    tripLabel: `${shortDate(order.pickupAt)} trip`,
    lines: (order.quotation?.lines ?? []).map((line) => ({ label: line.label, amount: line.amount })),
    total: payment.amount,
    cardLast4: payment.cardLast4,
    reference: payment.paymentNumber,
    status,
  }
}
