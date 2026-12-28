import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { getAssignmentChange, getChangeCandidates } from '../services/tripAssignmentApi'
import type { TripWindowChange } from '../types'

/** The trip whose assignment is being changed. */
export function useAssignmentChange(tripId: string) {
  const load = useCallback(() => getAssignmentChange(tripId), [tripId])
  return useAsyncData(load)
}

/** Who is free for the trip's window, or for the new times; loads again when the times change. */
export function useChangeCandidates(tripId: string, window: TripWindowChange | null) {
  const start = window?.plannedStart
  const end = window?.plannedEnd
  const load = useCallback(
    () => getChangeCandidates(tripId, start && end ? { plannedStart: start, plannedEnd: end } : null),
    [tripId, start, end],
  )
  return useAsyncData(load)
}
