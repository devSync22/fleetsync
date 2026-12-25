import { apiClient, ApiError, toApiError } from '@/services/apiClient'
import { downloadFile } from '@/services/fileDownload'
import type { InvoicePreview, PaymentHistoryQuery, PaymentHistoryResult, PaymentHistoryRow, PaymentResult, PaymentSummary } from '../types'
import {
  invoiceDownloadError,
  invoiceFileName,
  paymentErrorMessage,
  toPaymentHistoryResult,
  toPaymentResult,
  toInvoicePreview,
  toPaymentSummary,
  type ApiCheckout,
  type ApiOrderForInvoice,
  type ApiPaymentHistory,
  type ApiPaymentStatusResponse,
  type ApiQuotationForPayment,
} from './paymentsMapping'

/*
 * Card payments go through PayHere only; FleetSync never sees or stores card details.
 *
 *   1. getPaymentSummary  → GET  /api/customer/orders/{orderNumber}/quotation (what to pay)
 *   2. startCheckout      → POST /api/customer/orders/{orderNumber}/payments: the signed PayHere payload; the page
 *                           opens PayHere's window with it (payHereSdk.ts). PayHere posts the result to the API.
 *   3. getPaymentResult   → GET  /api/customer/payments/{paymentNumber}, polled by the result page while "pending"
 *   4. getPaymentHistory  → GET  /api/customer/payments?status&period&page&pageSize
 *   5. getInvoicePreview  → GET  /api/customer/payments/{paymentNumber} + GET /api/customer/orders/{orderNumber}
 *   6. downloadInvoice    → GET  /api/customer/invoices/{invoiceNumber}/pdf, saved as Invoice_INV-….pdf
 *
 * docs/design/payments-module-plan.md "As built (slice 1)" and "As built (invoices)". Everything is scoped to the
 * customer's company by the API.
 */

/** Rows per Payment history page (the Figma frame shows six). */
export const PAYMENT_HISTORY_PAGE_SIZE = 6

const orderPath = (orderId: string) => `/customer/orders/${encodeURIComponent(orderId)}`

/** Rethrows a failure with the wording the Payment page shows (see paymentErrorMessage). */
function withPaymentWording(orderId: string, caught: unknown): ApiError {
  const error = toApiError(caught)
  // A quotation that doesn't exist yet isn't a missing order: there is just nothing to pay.
  const status = error.errorCode === 'orders.no_quotation' ? 409 : error.status
  return new ApiError(paymentErrorMessage(orderId, error.errorCode, error), status, error.extensions)
}

/** What to pay for an accepted, unpaid order with a valid quotation; a 409 ApiError when it can't be paid now. */
export async function getPaymentSummary(orderId: string): Promise<PaymentSummary> {
  try {
    const { data } = await apiClient.get<ApiQuotationForPayment>(`${orderPath(orderId)}/quotation`)
    return toPaymentSummary(data)
  } catch (caught) {
    // toPaymentSummary's own 409s already carry the page's wording.
    if (caught instanceof ApiError && caught.errorCode.startsWith('payments.')) throw caught
    throw withPaymentWording(orderId, caught)
  }
}

export interface StartedCheckout {
  paymentNumber: string
  checkout: ApiCheckout['checkout']
}

/**
 * Starts (or reuses, within the API's timeout) a payment attempt and returns PayHere's signed payload.
 * 409: already paid, not payable, quotation expired; 503: PayHere isn't configured.
 */
export async function startCheckout(orderId: string): Promise<StartedCheckout> {
  try {
    const { data } = await apiClient.post<ApiCheckout>(`${orderPath(orderId)}/payments`)
    return { paymentNumber: data.paymentNumber, checkout: data.checkout }
  } catch (caught) {
    throw withPaymentWording(orderId, caught)
  }
}

/** One payment attempt; poll while it is "pending". */
export async function getPaymentResult(paymentNumber: string): Promise<PaymentResult> {
  try {
    const { data } = await apiClient.get<ApiPaymentStatusResponse>(`/customer/payments/${encodeURIComponent(paymentNumber)}`)
    return toPaymentResult(data)
  } catch (caught) {
    const error = toApiError(caught)
    if (error.status === 404) throw new ApiError(`We couldn’t find payment ${paymentNumber} in your account.`, 404, error.extensions)
    throw error
  }
}

/** The Payments page: KPIs over every payment, and one page of the filtered history. */
export async function getPaymentHistory(query: PaymentHistoryQuery): Promise<PaymentHistoryResult> {
  const { data } = await apiClient.get<ApiPaymentHistory>('/customer/payments', {
    params: { status: query.status, period: query.period, page: query.page, pageSize: PAYMENT_HISTORY_PAGE_SIZE },
  })
  return toPaymentHistoryResult(data)
}

/** The invoice preview of a paid history row (one with an invoice number). */
export async function getInvoicePreview(
  row: Pick<PaymentHistoryRow, 'paymentId' | 'orderId'> & { status: InvoicePreview['status'] },
): Promise<InvoicePreview> {
  const [payment, order] = await Promise.all([
    apiClient.get<ApiPaymentStatusResponse>(`/customer/payments/${encodeURIComponent(row.paymentId)}`),
    apiClient.get<ApiOrderForInvoice>(orderPath(row.orderId)),
  ])
  return toInvoicePreview(payment.data, order.data, row.status)
}

/** Downloads the invoice PDF and saves it as "Invoice_INV-2026-000001.pdf"; a clear ApiError when it fails. */
export async function downloadInvoice(invoiceNumber: string): Promise<void> {
  try {
    await downloadFile(`/customer/invoices/${encodeURIComponent(invoiceNumber)}/pdf`, invoiceFileName(invoiceNumber))
  } catch (caught) {
    throw invoiceDownloadError(invoiceNumber, toApiError(caught))
  }
}
