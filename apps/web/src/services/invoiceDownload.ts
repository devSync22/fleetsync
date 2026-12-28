import { ApiError, toApiError } from './apiClient'
import { downloadFile } from './fileDownload'

/*
 * The customer's invoice PDF: GET /api/customer/invoices/{invoiceNumber}/pdf (payments-module-plan.md "As built
 * (invoices)"). Shared by the Payments feature (history, preview, result page) and the customer Dashboard, so every
 * button saves the same file name and shows the same message when it fails.
 */

/** "Invoice_INV-2026-000001.pdf", the name the API gives the PDF. */
export const invoiceFileName = (invoiceNumber: string) => `Invoice_${invoiceNumber}.pdf`

/** A failed invoice download, in words the customer understands; other errors are kept as they are. */
export function invoiceDownloadError(invoiceNumber: string, error: ApiError): ApiError {
  if (error.status === 404) {
    return new ApiError(`We couldn’t find invoice ${invoiceNumber} in your account.`, 404, error.extensions)
  }
  return error
}

/** Downloads the invoice PDF and saves it as "Invoice_INV-2026-000001.pdf"; a clear ApiError when it fails. */
export async function downloadInvoice(invoiceNumber: string): Promise<void> {
  try {
    await downloadFile(`/customer/invoices/${encodeURIComponent(invoiceNumber)}/pdf`, invoiceFileName(invoiceNumber))
  } catch (caught) {
    throw invoiceDownloadError(invoiceNumber, toApiError(caught))
  }
}
