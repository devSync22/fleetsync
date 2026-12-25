import { useState } from 'react'
import { Banner } from '@/components/shared/Banner'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { ListSearchBox } from '@/components/shared/ListSearchBox'
import { PagedListCard } from '@/components/shared/PagedListCard'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { useCompanyList } from '../hooks/useCompanyList'
import { setCompanyActive } from '../services/adminUsersApi'
import type { CustomerCompany } from '../types'
import { CompaniesTable } from './CompaniesTable'
import { CompanySheet } from './CompanySheet'

const statusOptions = [
  { id: 'all', label: 'All statuses' },
  { id: 'active', label: 'Active' },
  { id: 'inactive', label: 'Inactive' },
]

/**
 * "Customer companies" tab (69:1216): filters, the companies table, and deactivating or reactivating a whole company
 * (every contact at once). The frame's balance filter and overdue banner need the Payments module and are left out.
 */
export function CompaniesTab() {
  const { state, retry, query, setQuery } = useCompanyList()
  const toggle = useAction(setCompanyActive)
  const [busyId, setBusyId] = useState<string | null>(null)
  const [viewing, setViewing] = useState<CustomerCompany | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  async function handleSetActive(company: CustomerCompany, isActive: boolean) {
    setBusyId(company.companyId)
    const updated = await toggle.run(company.companyId, isActive)
    setBusyId(null)
    if (!updated) return
    setNotice(
      isActive
        ? `${updated.name} was reactivated: its contacts can sign in again.`
        : `${updated.name} was deactivated: its contacts were signed out and can't sign in.`,
    )
    retry()
  }

  return (
    <div className="flex flex-col gap-5">
      {notice && (
        <Banner
          tone="success"
          title="Saved"
          message={notice}
          action={
            <Button type="button" variant="ghost" size="sm" onClick={() => setNotice(null)}>
              Dismiss
            </Button>
          }
        />
      )}
      {toggle.error && <Banner tone="danger" title="Couldn’t change the company" message={toggle.error.message} />}
      <PagedListCard
        state={state}
        retry={retry}
        noun="companies"
        onPageChange={(page) => setQuery('page', String(page))}
        filters={
          <>
            <ListSearchBox value={query.search} onChange={(v) => setQuery('search', v, { replace: true })} placeholder="Search company, BR no. or contact" />
            <FilterSelect label="Status" value={query.status} options={statusOptions} onChange={(v) => setQuery('status', v)} className="w-[200px]" />
          </>
        }
      >
        {(data) => <CompaniesTable companies={data.items} onView={setViewing} onSetActive={handleSetActive} busyId={busyId} />}
      </PagedListCard>
      {viewing && <CompanySheet company={viewing} onClose={() => setViewing(null)} />}
    </div>
  )
}
