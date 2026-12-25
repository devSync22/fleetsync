import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { parsePage, useUrlQuery } from '@/hooks/useUrlQuery'
import { getDrivers } from '../services/adminUsersApi'
import type { DriversQuery } from '../types'

/** "Drivers" tab: search, licence class, licence status and account filters and the page live in the URL. */
export function useDriverList() {
  const [query, setQuery] = useUrlQuery({ search: '', licenceClass: 'all', licence: 'all', account: 'all', page: '1' })
  const { search, licenceClass, licence, account } = query
  const page = parsePage(query.page)

  const load = useCallback(
    () =>
      getDrivers({
        search,
        licenceClass: licenceClass as DriversQuery['licenceClass'],
        licence: licence as DriversQuery['licence'],
        account: account as DriversQuery['account'],
        page,
      }),
    [search, licenceClass, licence, account, page],
  )
  const { state, retry } = useAsyncData(load)
  return { state, retry, query: { search, licenceClass, licence, account, page }, setQuery }
}
