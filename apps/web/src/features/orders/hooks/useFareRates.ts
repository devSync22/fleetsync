import { useAsyncData } from '@/hooks/useAsyncData'
import { getFareRates } from '../services/ordersApi'

/** LKR per km for each vehicle type, as the API prices the distance charge. */
export function useFareRates() {
  return useAsyncData(getFareRates)
}
