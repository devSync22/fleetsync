import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getTripCandidates } from '../services/tripCreationApi'

/** Vehicles, drivers and mechanics for one order's trip window. */
export function useTripCandidates(orderNumber: string) {
  const load = useCallback(() => getTripCandidates(orderNumber), [orderNumber])
  return useAsyncData(load)
}
