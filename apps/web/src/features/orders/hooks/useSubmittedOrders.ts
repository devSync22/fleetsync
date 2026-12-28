import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getSubmittedOrders } from '../services/ordersApi'
import type { OrderListQuery } from '../types'

/** One page of Submitted orders for the tab and filters; reloads whenever they change. */
export function useSubmittedOrders(query: OrderListQuery) {
  const { tab, search, pickupDate, payment, page } = query
  const load = useCallback(
    () => getSubmittedOrders({ tab, search, pickupDate, payment, page }),
    [tab, search, pickupDate, payment, page],
  )
  return useAsyncData(load)
}
