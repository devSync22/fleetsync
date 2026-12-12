import { Activity, TriangleAlert, Truck, Users } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { KpiCard } from '@/components/shared/KpiCard'
import { KpiCardSkeleton } from '@/components/shared/KpiCardSkeleton'
import { PageHeader } from '@/components/shared/PageHeader'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { Button } from '@/components/ui/button'
import { AllTripsCard } from '../components/AllTripsCard'
import { DriverUpdatesCard } from '../components/DriverUpdatesCard'
import { NeedsAttentionCard } from '../components/NeedsAttentionCard'
import { useTripsOverview } from '../hooks/useTripsOverview'
import { parseTripTab, tripTabs } from '../tripTabs'
import type { TripStatus } from '../types'

export function TripsPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const activeTab = parseTripTab(searchParams.get('status')).id
  const { state, retry } = useTripsOverview(activeTab)
  const data = state.status === 'success' ? state.data : null

  function selectTab(tab: TripStatus) {
    setSearchParams((params) => {
      const next = new URLSearchParams(params)
      if (tab === tripTabs[0].id) next.delete('status')
      else next.set('status', tab)
      return next
    })
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader
        title="Trips"
        description="Every trip and its status, from draft to completed. Drivers update the status from the Driver app when they start and complete a trip."
        actions={
          <Button asChild>
            <Link to="/coordinator/trips/new">Create trip</Link>
          </Button>
        }
      />

      {state.status === 'loading' && (
        <div aria-busy="true" aria-label="Loading trips" className="flex flex-col gap-6">
          <div className="grid grid-cols-2 gap-4 xl:grid-cols-4">
            {Array.from({ length: 4 }, (_, i) => (
              <KpiCardSkeleton key={i} />
            ))}
          </div>
          <TableSkeleton rows={5} />
        </div>
      )}

      {state.status === 'error' && (
        <Banner
          tone="danger"
          title="Couldn’t load trips"
          message={state.error.message}
          action={
            <Button type="button" variant="outline" size="sm" onClick={retry}>
              Try again
            </Button>
          }
        />
      )}

      {data && (
        <>
          <div className="grid grid-cols-2 gap-4 xl:grid-cols-4">
            <KpiCard
              icon={Activity}
              tone="info"
              label="In progress"
              value={data.kpis.inProgress}
              meta="Started by the driver"
            />
            <KpiCard
              icon={Users}
              tone="success"
              label="Assigned"
              value={data.kpis.assigned}
              meta="Waiting for the driver to start"
            />
            <KpiCard
              icon={TriangleAlert}
              tone="danger"
              label="Not started on time"
              value={data.kpis.notStartedOnTime}
              meta="Past its scheduled start"
            />
            <KpiCard
              icon={Truck}
              label="Completed today"
              value={data.kpis.completedToday}
              meta={`${data.kpis.endOdometerMissing} waiting for end odometer`}
            />
          </div>

          <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
            <DriverUpdatesCard updates={data.driverUpdates} />
            <NeedsAttentionCard items={data.attention} />
          </div>

          <AllTripsCard
            trips={data.trips}
            totalCount={data.totalCount}
            counts={data.counts}
            activeTab={activeTab}
            onSelectTab={selectTab}
          />
        </>
      )}
    </div>
  )
}
