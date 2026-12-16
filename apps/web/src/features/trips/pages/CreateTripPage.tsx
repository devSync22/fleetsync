import { useState, type ReactNode } from 'react'
import { PackageX } from 'lucide-react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { Breadcrumbs } from '@/components/shared/Breadcrumbs'
import { EmptyState } from '@/components/shared/EmptyState'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { InitialsAvatar } from '@/components/shared/InitialsAvatar'
import { PageHeader } from '@/components/shared/PageHeader'
import { StatusBadge } from '@/components/shared/StatusBadge'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useAction } from '@/hooks/useAction'
import { ChoiceCard } from '../components/ChoiceCard'
import { ChooseOrderDialog } from '../components/ChooseOrderDialog'
import { OrderSummaryStrip } from '../components/OrderSummaryStrip'
import { TripSummaryCard } from '../components/TripSummaryCard'
import { useReadyOrders } from '../hooks/useReadyOrders'
import { useTripCandidates } from '../hooks/useTripCandidates'
import { createTrip } from '../services/tripCreationApi'
import type { DriverCandidate, MechanicCandidate, ReadyOrder, TripCandidates, VehicleCandidate } from '../types'

const TRIPS_PATH = '/coordinator/trips'

type Show = 'free' | 'all'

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

function countLabel(free: number, total: number, noun: string, show: Show) {
  return show === 'free' ? `${free} of ${total} ${noun} are free for this trip` : `${total} ${noun} · ${free} free for this trip`
}

const showOptions = (noun: string) => [
  { id: 'free' as const, label: `Free ${noun}` },
  { id: 'all' as const, label: `All ${noun}` },
]

function Reason({ text }: { text: string | null }) {
  return text ? <span className="text-xs text-muted-foreground">{text}</span> : null
}

function CreateTripForm({ order, candidates }: { order: ReadyOrder; candidates: TripCandidates }) {
  const navigate = useNavigate()
  const [vehicleShow, setVehicleShow] = useState<Show>('free')
  const [driverShow, setDriverShow] = useState<Show>('free')
  const [mechanicShow, setMechanicShow] = useState<Show>('free')
  const [vehicleId, setVehicleId] = useState<string | null>(null)
  const [driverUserId, setDriverUserId] = useState<string | null>(null)
  const [mechanicUserId, setMechanicUserId] = useState<string | null>(null)
  const { run, pending, error } = useAction(createTrip)

  const free = <T extends { available: boolean }>(rows: T[], show: Show) => (show === 'all' ? rows : rows.filter((r) => r.available))
  const freeVehicles = candidates.vehicles.filter((v) => v.available).length
  const freeDrivers = candidates.drivers.filter((d) => d.available).length
  const freeMechanics = candidates.mechanics.filter((m) => m.available).length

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
        <ChoiceCard<VehicleCandidate>
          title="1. Choose a vehicle"
          subtitle={`${countLabel(freeVehicles, candidates.vehicles.length, 'vehicles', vehicleShow)} · needs ${order.vehicleTypeLabel}`}
          filter={<FilterSelect label="Filter vehicles" value={vehicleShow} onChange={setVehicleShow} options={showOptions('vehicles')} />}
          name="vehicle"
          mainHeader="Vehicle"
          renderMain={(v) => (
            <div className="flex flex-col gap-px">
              <span className="font-mono text-sm font-medium">{v.plate}</span>
              <span className="text-xs text-muted-foreground">{v.model}</span>
              <Reason text={v.reason} />
            </div>
          )}
          columns={[
            { header: 'Capacity', width: 'w-16', render: (v) => <span className="font-mono text-sm">{v.capacityTonnes} t</span> },
            { header: 'Home base', width: 'w-[120px]', render: (v) => v.homeBase },
            {
              header: 'Odometer',
              width: 'w-24',
              render: (v) => <span className="font-mono text-muted-foreground">{v.odometerKm.toLocaleString('en-LK')} km</span>,
            },
            { header: 'Status', width: 'w-[110px]', render: (v) => <StatusBadge status={v.status} /> },
          ]}
          rows={free(candidates.vehicles, vehicleShow)}
          getKey={(v) => v.id}
          isDisabled={(v) => !v.available}
          selected={vehicleId}
          onSelect={setVehicleId}
          footnote="Vehicles booked in this window (including the turnaround time), in maintenance or too small are greyed out."
          emptyText="No vehicle is free for this trip window. Show all vehicles to see why."
        />

        <ChoiceCard<DriverCandidate>
          title="2. Choose a driver"
          subtitle={countLabel(freeDrivers, candidates.drivers.length, 'drivers', driverShow)}
          filter={<FilterSelect label="Filter drivers" value={driverShow} onChange={setDriverShow} options={showOptions('drivers')} />}
          name="driver"
          mainHeader="Driver"
          renderMain={(d) => (
            <div className="flex items-center gap-2.5">
              <InitialsAvatar initials={d.initials} size={32} tone="surface" />
              <div className="flex flex-col gap-px">
                <span className="text-sm font-medium">{d.name}</span>
                {d.reason ? <Reason text={d.reason} /> : d.phone && <span className="text-xs text-muted-foreground">{d.phone}</span>}
              </div>
            </div>
          )}
          columns={[
            { header: 'Licence', width: 'w-20', render: (d) => d.licence },
            { header: 'Last trip ended', width: 'w-[120px]', render: (d) => d.lastTripEnded },
            {
              header: 'Trips this week',
              width: 'w-24',
              render: (d) => <span className="text-muted-foreground">{d.tripsThisWeek} {d.tripsThisWeek === 1 ? 'trip' : 'trips'}</span>,
            },
            { header: 'Status', width: 'w-[110px]', render: (d) => <StatusBadge status={d.status} /> },
          ]}
          rows={free(candidates.drivers, driverShow)}
          getKey={(d) => d.id}
          isDisabled={(d) => !d.available}
          selected={driverUserId}
          onSelect={setDriverUserId}
          emptyText="No driver with a valid licence for this vehicle type is free in the trip window. Show all drivers to see why."
        />

        <ChoiceCard<MechanicCandidate>
          title="3. Choose a mechanic"
          subtitle={`Covers breakdowns and repairs on this route · ${countLabel(freeMechanics, candidates.mechanics.length, 'mechanics', mechanicShow)}`}
          filter={<FilterSelect label="Filter mechanics" value={mechanicShow} onChange={setMechanicShow} options={showOptions('mechanics')} />}
          name="mechanic"
          mainHeader="Mechanic"
          renderMain={(m) => (
            <div className="flex items-center gap-2.5">
              <InitialsAvatar initials={m.initials} size={32} tone="surface" />
              <div className="flex flex-col gap-px">
                <span className="text-sm font-medium">{m.name}</span>
                {m.reason ? <Reason text={m.reason} /> : m.phone && <span className="text-xs text-muted-foreground">{m.phone}</span>}
              </div>
            </div>
          )}
          columns={[
            {
              header: 'Trips in window',
              width: 'w-28',
              render: (m) => (
                <span className="text-muted-foreground">
                  {m.overlappingTrips} of {m.maxTrips} trips
                </span>
              ),
            },
            { header: 'Status', width: 'w-[110px]', render: (m) => <StatusBadge status={m.status} /> },
          ]}
          rows={free(candidates.mechanics, mechanicShow)}
          getKey={(m) => m.id}
          isDisabled={(m) => !m.available}
          selected={mechanicUserId}
          onSelect={setMechanicUserId}
          footnote="A mechanic can cover a limited number of trips at the same time."
          emptyText="No mechanic is free in the trip window. Show all mechanics to see why."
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
