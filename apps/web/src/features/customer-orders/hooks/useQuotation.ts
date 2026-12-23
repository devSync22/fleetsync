import { useCallback, useMemo, useState } from 'react'
import { useNavigate } from 'react-router'
import { useAction } from '@/hooks/useAction'
import { useAsyncData, type AsyncState } from '@/hooks/useAsyncData'
import { ApiError } from '@/services/apiClient'
import { effectiveStatus } from '../quotationStatus'
import { acceptQuotation, declineQuotation, getQuotation } from '../services/customerOrdersApi'
import type { CustomerQuotation } from '../types'

/** Shown on Order details after accepting, while payment isn't connected yet. */
export const ACCEPTED_NOTICE = { title: 'Quotation accepted', message: 'Payment will be available soon.' }

/** Location state Order details reads for a one-off success message. */
export type OrderNotice = { notice?: { title: string; message: string } }

/**
 * The Fare quotation page's data and actions. Accepting opens the order; declining keeps the customer on the page,
 * which shows the declined quotation at once and then the refreshed one from the API. A 409 (expired, already
 * answered) also refreshes the quotation, so the page shows its real state next to the message.
 */
export function useQuotation(orderId: string) {
  const navigate = useNavigate()
  const load = useCallback(() => getQuotation(orderId), [orderId])
  const { state, retry, reload } = useAsyncData(load)
  const [decided, setDecided] = useState<CustomerQuotation | null>(null)

  // A 409 means the quotation changed (expired, already answered): load it again so the page shows its real state.
  const refreshOnConflict = useCallback(
    <Args extends unknown[]>(action: (...args: Args) => Promise<CustomerQuotation>) =>
      async (...args: Args) => {
        try {
          return await action(...args)
        } catch (error) {
          if (error instanceof ApiError && error.status === 409) reload()
          throw error
        }
      },
    [reload],
  )
  const acceptAction = useMemo(() => refreshOnConflict(acceptQuotation), [refreshOnConflict])
  const declineAction = useMemo(() => refreshOnConflict(declineQuotation), [refreshOnConflict])
  const accept = useAction(acceptAction)
  const decline = useAction(declineAction)

  let current: AsyncState<CustomerQuotation> = state
  // On Back/Forward between two orders the page stays mounted; don't show the previous quotation meanwhile.
  if (state.status === 'success' && state.data.orderId !== orderId) current = { status: 'loading' }
  // The answer just given, until the refreshed quotation (no longer awaiting) arrives.
  else if (decided?.orderId === orderId && !(state.status === 'success' && state.data.status !== 'awaiting')) {
    current = { status: 'success', data: decided }
  }

  const status = current.status === 'success' ? effectiveStatus(current.data, new Date()) : null

  // TODO(Payments): go back to `/customer/quotations/${orderId}/pay` once the Payments API exists.
  async function acceptAndOpenOrder() {
    const accepted = await accept.run(orderId)
    if (accepted) {
      const notice: OrderNotice = { notice: ACCEPTED_NOTICE }
      navigate(`/customer/orders/${orderId}`, { state: notice })
    }
  }

  /** Resolves to true when the quotation was declined (so the dialog can close). */
  async function declineWithReason(reason: string) {
    const declined = await decline.run(orderId, reason)
    if (!declined) return false
    setDecided(declined)
    reload()
    return true
  }

  /** A 409 from either answer, shown once above the page (the buttons and dialog may be gone after the refresh). */
  const conflict = [accept.error, decline.error].find((error) => error?.status === 409) ?? null

  return {
    state: current,
    conflict,
    status,
    retry,
    acceptAndOpenOrder,
    accepting: accept.pending,
    acceptError: accept.error,
    declineWithReason,
    declining: decline.pending,
    declineError: decline.error,
  }
}
