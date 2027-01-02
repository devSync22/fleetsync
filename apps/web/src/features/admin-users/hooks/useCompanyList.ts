import { useCallback } from 'react'
import { useAsyncData } from '@/hooks/useAsyncData'
import { parsePage, useUrlQuery } from '@/hooks/useUrlQuery'
import { getCompanies } from '../services/adminUsersApi'
import type { CompanyStatus } from '../types'

/** "Customer companies" tab: search, status filter and the page live in the URL. */
export function useCompanyList() {
  const [query, setQuery] = useUrlQuery({ search: '', status: 'all', page: '1' })
  const { search, status } = query
  const page = parsePage(query.page)

  const load = useCallback(() => getCompanies({ search, status: status as CompanyStatus | 'all', page }), [search, status, page])
  const { state, retry } = useAsyncData(load)
  return { state, retry, query: { search, status, page }, setQuery }
}
