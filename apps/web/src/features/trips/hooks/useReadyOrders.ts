import { useAsyncData } from '@/hooks/useAsyncData'
import { getReadyOrders } from '../services/tripCreationApi'

export function useReadyOrders() {
  return useAsyncData(getReadyOrders)
}
