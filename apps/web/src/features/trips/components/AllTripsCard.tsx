import { useState } from 'react'
import { EmptyState } from '@/components/shared/EmptyState'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { InfoNote } from '@/components/shared/InfoNote'
import { SectionCard } from '@/components/shared/SectionCard'
import { StatusTabs } from '@/components/shared/StatusTabs'
import { sortTrips, tripSortOptions, tripTabs, type TripSort } from '../tripTabs'
import type { TripListItem, TripStatus } from '../types'
import { TripsTable } from './TripsTable'

type AllTripsCardProps = {
  /** The trips of the active tab (one page). */
  trips: TripListItem[]
  /** Trips in the active tab, for the "showing the first N" note. */
  totalCount: number
  counts: Record<TripStatus, number>
  activeTab: TripStatus
  onSelectTab: (tab: TripStatus) => void
}

export function AllTripsCard({ trips, totalCount, counts, activeTab, onSelectTab }: AllTripsCardProps) {
  const [sort, setSort] = useState<TripSort>('scheduled')
  const tab = tripTabs.find((t) => t.id === activeTab) ?? tripTabs[0]
  const tabs = tripTabs.map((t) => ({ id: t.id, label: t.label, count: counts[t.id] }))
  const visible = sortTrips(trips, sort)

  return (
    <SectionCard
      title="All trips"
      subtitle="Open a trip to see its details and manage it"
      action={<FilterSelect label="Sort trips" value={sort} options={tripSortOptions} onChange={setSort} />}
    >
      <div className="px-5 pt-3">
        <StatusTabs label="Trip status" tabs={tabs} activeId={tab.id} onChange={onSelectTab} />
      </div>
      {visible.length > 0 ? (
        <>
          <TripsTable trips={visible} />
          {totalCount > trips.length && (
            <InfoNote className="px-5 py-3">
              Showing the {trips.length} trips with the latest start times of {totalCount}.
            </InfoNote>
          )}
        </>
      ) : (
        <EmptyState bare icon={tab.empty.icon} title={tab.empty.title} description={tab.empty.description} />
      )}
    </SectionCard>
  )
}
