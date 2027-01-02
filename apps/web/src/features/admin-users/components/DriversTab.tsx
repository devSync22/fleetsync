import { Banner } from '@/components/shared/Banner'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { ListSearchBox } from '@/components/shared/ListSearchBox'
import { PagedListCard } from '@/components/shared/PagedListCard'
import { licenceClasses, licenceClassLabels } from '@/lib/licenceClasses'
import { useDriverList } from '../hooks/useDriverList'
import type { DriverRow } from '../types'
import { DriversTable } from './DriversTable'

const classOptions = [
  { id: 'all', label: 'All licence classes' },
  ...licenceClasses.map((c) => ({ id: c, label: licenceClassLabels[c] })),
]
// Trip-based states (assigned, on trip) live in the Trips module, so the tab filters on the licence and the account.
const licenceOptions = [
  { id: 'all', label: 'All licences' },
  { id: 'valid', label: 'Valid' },
  { id: 'expiring', label: 'Expiring soon' },
  { id: 'expired', label: 'Expired' },
  { id: 'missing', label: 'No expiry recorded' },
]
const accountOptions = [
  { id: 'all', label: 'All accounts' },
  { id: 'active', label: 'Active' },
  { id: 'deactivated', label: 'Deactivated' },
]

/** One driver's licence problem, as a sentence part. */
function problemOf(d: DriverRow) {
  if (d.licenceStatus === 'expiring') return `${d.name}’s licence expires in ${d.expiresInDays} days`
  if (d.licenceStatus === 'missing') return `${d.name}’s licence has no expiry date recorded`
  return `${d.name}’s has expired`
}

/** "Rasika Silva’s licence expires in 14 days and Chathura Weerasinghe’s has expired." */
function attentionMessage(drivers: DriverRow[]) {
  const parts = drivers.map(problemOf)
  const sentence = parts.length > 1 ? `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}` : parts[0]
  return `${sentence}. Drivers with an expired or unrecorded licence cannot be assigned to trips.`
}

type DriversTabProps = {
  onView: (userId: string) => void
  onChangeRole: (userId: string) => void
  onDeactivate: (userId: string) => void
}

/** "Drivers" tab (65:1185): licence warnings banner, filters and the drivers table. */
export function DriversTab({ onView, onChangeRole, onDeactivate }: DriversTabProps) {
  const { state, retry, query, setQuery } = useDriverList()
  const attention = state.status === 'success' ? state.data.attention : []

  return (
    <div className="flex flex-col gap-5">
      {attention.length > 0 && (
        <Banner
          tone="pending"
          title={`${attention.length} driver ${attention.length === 1 ? 'licence needs' : 'licences need'} attention`}
          message={attentionMessage(attention)}
        />
      )}
      <PagedListCard
        state={state}
        retry={retry}
        noun="drivers"
        onPageChange={(page) => setQuery('page', String(page))}
        filters={
          <>
            <ListSearchBox value={query.search} onChange={(v) => setQuery('search', v, { replace: true })} placeholder="Search name, phone or licence no." />
            <FilterSelect label="Licence class" value={query.licenceClass} options={classOptions} onChange={(v) => setQuery('licenceClass', v)} className="w-[200px]" />
            <FilterSelect label="Licence" value={query.licence} options={licenceOptions} onChange={(v) => setQuery('licence', v)} className="w-[200px]" />
            <FilterSelect label="Account" value={query.account} options={accountOptions} onChange={(v) => setQuery('account', v)} className="w-[180px]" />
          </>
        }
      >
        {(data) => <DriversTable drivers={data.items} onView={onView} onChangeRole={onChangeRole} onDeactivate={onDeactivate} />}
      </PagedListCard>
    </div>
  )
}
