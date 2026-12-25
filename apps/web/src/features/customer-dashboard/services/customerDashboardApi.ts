import { apiClient, ApiError, toApiError } from '@/services/apiClient'
import { downloadFile } from '@/services/fileDownload'
import type { CustomerDashboard } from '../types'
import { toCustomerDashboard, type ApiCustomerDashboard } from './customerDashboardMapping'

/*
 * GET /api/customer/dashboard (KAN-253, docs/design/orders-module-plan.md "As built (customer slice 3)"): everything
 * the dashboard shows, in one call, scoped to the signed-in customer's company by the API. A company with no orders
 * gets zeros, nulls and empty lists. customerDashboardMapping.ts writes the labels and captions.
 * A recent payment's Invoice button downloads GET /api/customer/invoices/{invoiceNumber}/pdf
 * (payments-module-plan.md "As built (invoices)"); `invoiceId` is that invoice number.
 */

/** The customer dashboard summary, in one call. */
export async function getCustomerDashboard(): Promise<CustomerDashboard> {
  const { data } = await apiClient.get<ApiCustomerDashboard>('/customer/dashboard')
  return toCustomerDashboard(data)
}

/** Downloads a recent payment's invoice PDF as "Invoice_INV-2026-000001.pdf"; a clear ApiError when it fails. */
export async function downloadInvoice(invoiceNumber: string): Promise<void> {
  try {
    await downloadFile(`/customer/invoices/${encodeURIComponent(invoiceNumber)}/pdf`, `Invoice_${invoiceNumber}.pdf`)
  } catch (caught) {
    const error = toApiError(caught)
    if (error.status === 404) throw new ApiError(`We couldn’t find invoice ${invoiceNumber} in your account.`, 404, error.extensions)
    throw error
  }
}
