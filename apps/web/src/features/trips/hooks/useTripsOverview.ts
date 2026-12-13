import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getTripsOverview } from '../services/tripsApi'
import type { TripStatus } from '../types'

/** The Trips page for one status tab; switching tabs keeps the old rows on screen until the new ones arrive. */
export function useTripsOverview(status: TripStatus) {
  const load = useCallback(() => getTripsOverview(status), [status])
  return useAsyncData(load)
}
