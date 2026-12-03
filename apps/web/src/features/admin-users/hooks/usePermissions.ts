import { useAsyncData } from '@/hooks/useAsyncData'
import { getPermissions } from '../services/adminUsersMockApi'

/** The read-only Roles & permissions matrix. */
export function usePermissions() {
  return useAsyncData(getPermissions)
}
