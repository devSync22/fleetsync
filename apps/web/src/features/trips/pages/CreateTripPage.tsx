import { useState, type ReactNode } from 'react'
import { PackageX } from 'lucide-react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { Breadcrumbs } from '@/components/shared/Breadcrumbs'
import { EmptyState } from '@/components/shared/EmptyState'
import { PageHeader } from '@/components/shared/PageHeader'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useAction } from '@/hooks/useAction'
import { CandidateChoices, type CandidateSelection } from '../components/CandidateChoices'
import { ChooseOrderDialog } from '../components/ChooseOrderDialog'
import { OrderSummaryStrip } from '../components/OrderSummaryStrip'
import { TripSummaryCard } from '../components/TripSummaryCard'
import { useReadyOrders } from '../hooks/useReadyOrders'
import { useTripCandidates } from '../hooks/useTripCandidates'
import { createTrip } from '../services/tripCreationApi'
import type { ReadyOrder, TripCandidates } from '../types'

const TRIPS_PATH = '/coordinator/trips'

function RetryBanner({ title, message, onRetry }: { title: string; message: string; onRetry: () => void }) {
  return (
    <Banner
      tone="danger"
      title={title}
      message={message}
      action={
        <Button type="button" variant="outline" size="sm" onClick={onRetry}>
          Try again
        </Button>
      }
    />
  )
}

/** "Create trip" (124:4326). Without `?order=` it first asks which paid order to use (518:11998). */
export function CreateTripPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const navigate = useNavigate()
  const orderId = searchParams.get('order')
  const { state, retry } = useReadyOrders()

  const header = (
    <PageHeader
      title="Create trip"
      description="Pick an available vehicle, driver and mechanic for this order. Only those free for the whole trip window can be chosen."
    />
  )

  if (state.status === 'loading') {
    return (
      <div aria-busy="true" aria-label="Loading create trip" className="flex flex-col gap-6">
        {header}
        <Skeleton className="h-[72px] w-full rounded-xl" />
        <TableSkeleton rows={4} />
      </div>
    )
  }

  if (state.status === 'error') {
    return (
      <div className="flex flex-col gap-6">
        {header}
        <RetryBanner title="Couldn’t load the paid orders" message={state.error.message} onRetry={retry} />
      </div>
    )
  }

  const orders = state.data

  if (!orderId) {
    return (
      <div className="flex flex-col gap-6">
        {header}
        <ChooseOrderDialog
          open
          orders={orders}
          onClose={() => navigate(TRIPS_PATH)}
          onContinue={(id) => setSearchParams({ order: id })}
        />
      </div>
    )
  }

  const order = orders.find((o) => o.orderId === orderId)
  if (!order) {
    return (
      <div className="flex flex-col gap-6">
        {header}
        <EmptyState
          className="mx-auto w-[380px]"
          icon={PackageX}
          tone="pending"
          title={`${orderId} can’t be turned into a trip`}
          description="Only paid orders without a trip can be used. It may already have a trip, or still be waiting for payment."
          action={
            <Button asChild variant="outline">
              <Link to={`${TRIPS_PATH}/new`}>Choose another order</Link>
            </Button>
          }
        />
      </div>
    )
  }

  return <CreateTripContent key={order.orderId} order={order} header={header} />
}

/** The order strip plus the candidates for its trip window, loaded once the order is known. */
function CreateTripContent({ order, header }: { order: ReadyOrder; header: ReactNode }) {
  const { state, retry } = useTripCandidates(order.orderId)

  return (
    <div className="flex flex-col gap-6">
      <Breadcrumbs
        items={[
          { label: 'Submitted orders', to: '/coordinator/orders' },
          { label: order.orderId, mono: true },
          { label: 'Create trip' },
        ]}
      />
      {header}
      <OrderSummaryStrip order={order} />

      {state.status === 'loading' && (
        <div aria-busy="true" aria-label="Loading free vehicles and staff">
          <TableSkeleton rows={4} />
        </div>
      )}
      {state.status === 'error' && (
        <RetryBanner title="Couldn’t load free vehicles and staff" message={state.error.message} onRetry={retry} />
      )}
      {state.status === 'success' && <CreateTripForm order={order} candidates={state.data} />}
    </div>
  )
}

function CreateTripForm({ order, candidates }: { order: ReadyOrder; candidates: TripCandidates }) {
  const navigate = useNavigate()
  const [selection, setSelection] = useState<CandidateSelection>({ vehicleId: null, driverUserId: null, mechanicUserId: null })
  const { run, pending, error } = useAction(createTrip)
  const { vehicleId, driverUserId, mechanicUserId } = selection

  const vehicle = candidates.vehicles.find((v) => v.id === vehicleId) ?? null
  const driver = candidates.drivers.find((d) => d.id === driverUserId) ?? null
  const mechanic = candidates.mechanics.find((m) => m.id === mechanicUserId) ?? null

  async function create() {
    if (!vehicleId || !driverUserId || !mechanicUserId) return
    const result = await run({ orderId: order.orderId, vehicleId, driverUserId, mechanicUserId })
    if (result) navigate(`${TRIPS_PATH}/${result.tripId}/created`)
  }

  return (
    <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_380px]">
      <div className="flex min-w-0 flex-col gap-5">
        <CandidateChoices
          candidates={candidates}
          vehicleTypeLabel={order.vehicleTypeLabel}
          selection={selection}
          onChange={setSelection}
        />
      </div>

      <div className="xl:sticky xl:top-6">
        <TripSummaryCard
          order={order}
          vehicle={vehicle}
          driver={driver}
          mechanic={mechanic}
          pending={pending}
          error={error}
          onCreate={create}
          onCancel={() => navigate('/coordinator/orders?status=ready-for-trip')}
        />
      </div>
    </div>
  )
}
