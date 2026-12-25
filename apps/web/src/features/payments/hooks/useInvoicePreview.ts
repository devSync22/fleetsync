import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getInvoicePreview } from '../services/paymentsApi'
import type { InvoicePreview, PaymentHistoryRow } from '../types'

/**
 * The Invoice preview of the selected history row: loads the payment and its order when the selection changes.
 * No row (nothing selected, or a failed payment) means no preview and nothing loading.
 */
export function useInvoicePreview(row: PaymentHistoryRow | null) {
  const paymentId = row?.paymentId ?? null
  const orderId = row?.orderId ?? null
  const status: InvoicePreview['status'] | null = row && row.invoiceId && row.status !== 'failed' ? row.status : null

  const load = useCallback(
    () =>
      paymentId && orderId && status
        ? getInvoicePreview({ paymentId, orderId, status })
        : Promise.resolve<InvoicePreview | null>(null),
    [paymentId, orderId, status],
  )
  const { state, retry } = useAsyncData(load)

  if (!status) return { invoice: null, loading: false, error: null, retry }
  return {
    invoice: state.status === 'success' ? state.data : null,
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.error : null,
    retry,
  }
}
