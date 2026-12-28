import { useCallback, useEffect, useState } from 'react'
import { useAsyncData, type AsyncState } from '@/hooks/useAsyncData'
import { getPaymentResult } from '../services/paymentsApi'
import type { PaymentResult } from '../types'

export const POLL_MS = 2000
/** Stop asking after about a minute; the page then says the payment is still processing. */
export const MAX_POLLS = 30

/**
 * The Payment result page (PayHere's return URL). The outcome always comes from the API, never from the URL:
 * while the payment is "pending" it asks again every 2 seconds, quietly (no loading state in between), up to
 * MAX_POLLS times. Then `stillProcessing` is true until `checkAgain` starts another round.
 */
export function usePaymentResult(paymentId: string) {
  const load = useCallback(() => getPaymentResult(paymentId), [paymentId])
  const { state, retry } = useAsyncData(load)
  const [polled, setPolled] = useState<PaymentResult | null>(null)
  // Polls made in this round, for this payment; failed polls count too.
  const [round, setRound] = useState({ paymentId, polls: 0 })
  const polls = round.paymentId === paymentId ? round.polls : 0

  let current: AsyncState<PaymentResult> = state
  if (state.status === 'success') {
    if (state.data.paymentId !== paymentId) current = { status: 'loading' }
    else if (polled?.paymentId === paymentId) current = { status: 'success', data: polled }
  }
  const pending = current.status === 'success' && current.data.status === 'pending'
  const stillProcessing = pending && polls >= MAX_POLLS

  useEffect(() => {
    if (!pending || polls >= MAX_POLLS) return
    let cancelled = false
    const timer = setTimeout(() => {
      getPaymentResult(paymentId)
        .then((result) => {
          if (!cancelled) setPolled(result)
        })
        // A failed poll just tries again on the next tick.
        .catch(() => undefined)
        .finally(() => {
          if (!cancelled) setRound({ paymentId, polls: polls + 1 })
        })
    }, POLL_MS)
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [pending, paymentId, polls])

  const checkAgain = useCallback(() => setRound({ paymentId, polls: 0 }), [paymentId])

  return { state: current, retry, stillProcessing, checkAgain }
}
