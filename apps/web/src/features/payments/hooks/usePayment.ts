import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { useAction } from '@/hooks/useAction'
import { useAsyncData, type AsyncState } from '@/hooks/useAsyncData'
import { loadPayHere, payWithPayHere } from '../services/payHereSdk'
import { getPaymentSummary, startCheckout } from '../services/paymentsApi'
import type { PaymentSummary } from '../types'

/** Starts the checkout, then opens PayHere's window with the signed payload. */
async function checkoutAndPay(orderId: string) {
  const { paymentNumber, checkout } = await startCheckout(orderId)
  const outcome = await payWithPayHere(checkout)
  return { paymentNumber, outcome }
}

/**
 * The Payment page: the summary to pay, and "Pay" which starts the checkout and opens PayHere. When PayHere reports
 * it's done the page goes to the result page, which asks the API for the real outcome. Closing PayHere's window
 * leaves the attempt open (the API reuses it on the next "Pay").
 */
export function usePayment(orderId: string) {
  const navigate = useNavigate()
  const load = useCallback(() => getPaymentSummary(orderId), [orderId])
  const { state, retry } = useAsyncData(load)
  const pay = useAction(checkoutAndPay)
  const [dismissedFor, setDismissedFor] = useState<string | null>(null)

  // Only this page loads PayHere's SDK; start early so the window opens quickly. A failure shows on "Pay".
  useEffect(() => {
    loadPayHere().catch(() => undefined)
  }, [])

  // On Back/Forward between two orders the page stays mounted; don't show the previous summary meanwhile.
  const current: AsyncState<PaymentSummary> =
    state.status === 'success' && state.data.orderId !== orderId ? { status: 'loading' } : state

  async function payNow() {
    setDismissedFor(null)
    const result = await pay.run(orderId)
    if (!result) return
    if (result.outcome === 'completed') navigate(`/customer/payments/${encodeURIComponent(result.paymentNumber)}`)
    else setDismissedFor(orderId)
  }

  return {
    state: current,
    retry,
    payNow,
    paying: pay.pending,
    payError: pay.error,
    /** True after the customer closed PayHere's window without paying. */
    dismissed: dismissedFor === orderId,
  }
}
