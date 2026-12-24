import { formatLKR } from '@/lib/utils'
import { apiClient, ApiError, toApiError } from '@/services/apiClient'
import { registerMockOrderStore } from '@/services/mockOrderStore'
import { MOCK_NOW, myOrdersMock } from '../mocks/myOrdersMock'
import { orderDetailsMock, progress } from '../mocks/orderDetailsMock'
import { quotationsMock } from '../mocks/quotationsMock'
import type {
  CreatedOrder,
  CustomerOrderDetail,
  CustomerOrderStatus,
  CustomerQuotation,
  MyOrdersQuery,
  MyOrdersResult,
  NewOrderDraft,
  QuotationListQuery,
  QuotationListResult,
} from '../types'
import {
  toMyOrdersResult,
  toOrderDetail,
  toPlaceOrderRequest,
  type ApiCustomerOrderDetail,
  type ApiCustomerOrderList,
  type ApiPlacedOrder,
} from './customerOrdersMapping'
import {
  quotationErrorMessage,
  toCustomerQuotation,
  toQuotationListResult,
  type ApiCustomerQuotation,
  type ApiCustomerQuotationList,
} from './quotationMapping'

/*
 * My orders, Order details and New order call the customer orders API (/api/customer/orders,
 * docs/design/orders-module-plan.md "As built (customer slice 1)"); the Fare quotation page and the Quotations list
 * call the customer quotation API (/api/customer/orders/{orderNumber}/quotation, /api/customer/quotations,
 * "As built (customer slice 2)"). customerOrdersMapping.ts and quotationMapping.ts turn their values into the labels
 * the components show. Everything is scoped to the signed-in customer's company by the API.
 *
 * The in-memory mocks below remain only for the shared mock store (registerMockOrderStore), which the still-mocked
 * Payments pages and customer dashboard read.
 */

/** Rows per My orders page (the Figma frame shows seven). */
export const MY_ORDERS_PAGE_SIZE = 7

/* ───────────── My orders, Order details, New order (API) ───────────── */

/** One page of the company's orders in a tab, with the tab counts for the same search and period. */
export async function getMyOrders(query: MyOrdersQuery): Promise<MyOrdersResult> {
  const { data } = await apiClient.get<ApiCustomerOrderList>('/customer/orders', {
    params: {
      tab: query.tab,
      search: query.search.trim() || undefined,
      period: query.period,
      page: query.page,
      pageSize: MY_ORDERS_PAGE_SIZE,
    },
  })
  return toMyOrdersResult(data)
}

/** One order of the customer's company. Rejects with a 404 ApiError for an unknown order or another company's. */
export async function getOrderDetail(orderId: string): Promise<CustomerOrderDetail> {
  const { data } = await apiClient.get<ApiCustomerOrderDetail>(`/customer/orders/${encodeURIComponent(orderId)}`)
  return toOrderDetail(data)
}

/**
 * Places a transport order; it starts as "Pending review" until a coordinator quotes it. A 400 carries field
 * errors (`fieldErrors`) that the wizard shows on its fields (see toWizardErrors).
 */
export async function createOrder(draft: NewOrderDraft): Promise<CreatedOrder> {
  const { data } = await apiClient.post<ApiPlacedOrder>('/customer/orders', toPlaceOrderRequest(draft))
  return { orderId: data.orderNumber }
}

/* ───────────── Fare quotations and the Quotations list (API) ───────────── */

/** Rows per Quotations page, like My orders. */
export const QUOTATIONS_PAGE_SIZE = 7

const quotationPath = (orderId: string) => `/customer/orders/${encodeURIComponent(orderId)}/quotation`

/** Accept / decline: rethrows a failure with the wording the page shows (see quotationErrorMessage). */
async function answer(orderId: string, call: () => Promise<{ data: ApiCustomerQuotation }>): Promise<CustomerQuotation> {
  try {
    const { data } = await call()
    return toCustomerQuotation(data)
  } catch (caught) {
    const error = toApiError(caught)
    throw new ApiError(quotationErrorMessage(error, orderId), error.status, error.extensions)
  }
}

/**
 * The order's current quotation. Opening it counts as a view for the coordinator while it can still be answered.
 * Rejects with a 404 ApiError when the order has no quotation yet (or isn't the company's).
 */
export async function getQuotation(orderId: string): Promise<CustomerQuotation> {
  const { data } = await apiClient.get<ApiCustomerQuotation>(quotationPath(orderId))
  return toCustomerQuotation(data)
}

/** Accepts a still-valid quotation: the order becomes "Accepted" and waits for payment. Accepting again is a no-op. */
export async function acceptQuotation(orderId: string): Promise<CustomerQuotation> {
  return answer(orderId, () => apiClient.post<ApiCustomerQuotation>(`${quotationPath(orderId)}/accept`))
}

/** Declines a still-valid quotation with a reason (required, 1–500 characters; a 400 carries the `reason` field error). */
export async function declineQuotation(orderId: string, reason: string): Promise<CustomerQuotation> {
  return answer(orderId, () => apiClient.post<ApiCustomerQuotation>(`${quotationPath(orderId)}/decline`, { reason }))
}

/** One page of the company's quotations in a tab, with the tab counts and the soonest awaiting one (all pages). */
export async function getMyQuotations(query: QuotationListQuery): Promise<QuotationListResult> {
  const { data } = await apiClient.get<ApiCustomerQuotationList>('/customer/quotations', {
    params: { tab: query.tab, page: query.page, pageSize: QUOTATIONS_PAGE_SIZE },
  })
  return toQuotationListResult(data)
}

/* ───────────── Used only by the mock store below ───────────── */

/**
 * "Now" on the mock calendar, for the mocked Payments pages and customer dashboard (through the mock store).
 * Remove together with services/mockOrderStore.ts once those use the API.
 */
export function currentTime() {
  return new Date(MOCK_NOW)
}

/** Moves a mock order to `status` in both the My orders and Order details mocks (the mock store only). */
function updateOrder(orderId: string, status: CustomerOrderStatus, change: (detail: CustomerOrderDetail) => Partial<CustomerOrderDetail>) {
  const row = myOrdersMock.find((o) => o.orderId === orderId)
  if (row) row.status = status
  const index = orderDetailsMock.findIndex((o) => o.orderId === orderId)
  if (index >= 0) {
    const detail = orderDetailsMock[index]
    orderDetailsMock[index] = { ...detail, status, ...change(detail) }
  }
}

/* ───────────── Mock store shared with features/payments ───────────── */

// Lets the payments mock read and update these in-memory orders without importing this feature.
// Remove together with services/mockOrderStore.ts once the API exists.
registerMockOrderStore({
  now: currentTime,

  // Read-only view for the customer dashboard. Copies, so its React state never shares these objects.
  listOrders() {
    const listed = new Set(myOrdersMock.map((o) => o.orderId))
    const rows = [
      ...myOrdersMock,
      ...orderDetailsMock.filter((d) => !listed.has(d.orderId)).map((d) => ({ ...d, cargo: d.cargoSummary })),
    ]
    return rows.map((row) => {
      const detail = orderDetailsMock.find((d) => d.orderId === row.orderId)
      const quotation = quotationsMock.find((q) => q.orderId === row.orderId)
      const payment = detail?.payment
      return structuredClone({
        orderId: row.orderId,
        inMyOrders: listed.has(row.orderId),
        placedLabel: row.placedLabel,
        route: row.route,
        cargo: row.cargo,
        status: row.status,
        quotation: quotation ? { status: quotation.status, total: quotation.total, validUntil: quotation.validUntil } : null,
        // Mock trips always have a vehicle, driver and window; only API orders may lack them.
        trip: detail?.trip
          ? { ...detail.trip, vehicle: detail.trip.vehicle ?? '—', driver: detail.trip.driver ?? '—', window: detail.trip.window ?? '—' }
          : null,
        steps: detail?.progress.map((step) => ({ id: step.id, caption: step.caption })) ?? [],
        payment: payment
          ? {
              status: payment.status,
              amount: payment.quotationAmount,
              paidOnLabel: payment.paidOn,
              invoiceId: payment.invoiceId ?? null,
            }
          : null,
      })
    })
  },

  getOrderForPayment(orderId) {
    const detail = orderDetailsMock.find((o) => o.orderId === orderId)
    if (!detail) return null
    const quotation = quotationsMock.find((q) => q.orderId === orderId)
    return {
      orderId,
      orderStatus: detail.status,
      route: detail.route,
      pickupLabel: quotation?.order.pickup.when ?? detail.pickup.when,
      paymentStatus: detail.payment?.status ?? null,
      quotation: quotation
        ? {
            status: quotation.status,
            total: quotation.total,
            validUntil: quotation.validUntil,
            lines: quotation.lines.map((line) => ({ label: line.label, amount: line.amount })),
          }
        : null,
    }
  },

  markOrderPaid(orderId, payment) {
    // The order stays "accepted" (there is no separate paid status); Order details shows it as paid
    // and the Trip scheduled step becomes the current one.
    updateOrder(orderId, 'accepted', (detail) => ({
      progress: progress(
        [detail.progress[0].caption, formatLKR(payment.amount), payment.paidOnLabel, 'Being scheduled'],
        3,
        'current',
      ),
      updates: [
        { title: 'Payment received', detail: `${formatLKR(payment.amount)} · online`, when: payment.paidOnLabel, tone: 'success' },
        ...detail.updates,
      ],
      payment: {
        quotationAmount: payment.amount,
        paidOn: payment.paidOnLabel,
        method: `Online · Card ending ${payment.cardLast4}`,
        reference: payment.reference,
        status: 'paid',
        invoiceId: payment.invoiceId,
      },
    }))
  },
})
