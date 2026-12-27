import { apiClient, ApiError, toApiError } from '@/services/apiClient'
import type {
  CreatedOrder,
  CustomerOrderDetail,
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
