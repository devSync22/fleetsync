import { useState } from 'react'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { InitialsAvatar } from '@/components/shared/InitialsAvatar'
import { StatusBadge } from '@/components/shared/StatusBadge'
import type { DriverCandidate, MechanicCandidate, TripCandidates, VehicleCandidate } from '../types'
import { ChoiceCard } from './ChoiceCard'

type Show = 'free' | 'all'

export type CandidateSelection = {
  vehicleId: string | null
  driverUserId: string | null
  mechanicUserId: string | null
}

type CandidateChoicesProps = {
  candidates: TripCandidates
  /** "Heavy · 9 t": the vehicle type the trip was quoted for. */
  vehicleTypeLabel: string
  selection: CandidateSelection
  onChange: (selection: CandidateSelection) => void
  /** On Change assignment: who is on the trip now, tagged "Current" in the tables. */
  current?: CandidateSelection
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

function CurrentTag({ show }: { show: boolean }) {
  return show ? (
    <span className="ml-2 rounded bg-secondary px-1.5 py-px align-middle font-sans text-[11px] font-medium text-muted-foreground">
      Current
    </span>
  ) : null
}

const freeOnly = <T extends { available: boolean }>(rows: T[], show: Show) => (show === 'all' ? rows : rows.filter((r) => r.available))
const freeCount = (rows: { available: boolean }[]) => rows.filter((r) => r.available).length

/** "1. Choose a vehicle", "2. Choose a driver", "3. Choose a mechanic": the tables Create trip and Change assignment share. */
export function CandidateChoices({ candidates, vehicleTypeLabel, selection, onChange, current }: CandidateChoicesProps) {
  const [vehicleShow, setVehicleShow] = useState<Show>('free')
  const [driverShow, setDriverShow] = useState<Show>('free')
  const [mechanicShow, setMechanicShow] = useState<Show>('free')

  return (
    <>
      <ChoiceCard<VehicleCandidate>
        title="1. Choose a vehicle"
        subtitle={`${countLabel(freeCount(candidates.vehicles), candidates.vehicles.length, 'vehicles', vehicleShow)} · needs ${vehicleTypeLabel}`}
        filter={<FilterSelect label="Filter vehicles" value={vehicleShow} onChange={setVehicleShow} options={showOptions('vehicles')} />}
        name="vehicle"
        mainHeader="Vehicle"
        renderMain={(v) => (
          <div className="flex flex-col gap-px">
            <span className="font-mono text-sm font-medium">
              {v.plate}
              <CurrentTag show={current?.vehicleId === v.id} />
            </span>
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
        rows={freeOnly(candidates.vehicles, vehicleShow)}
        getKey={(v) => v.id}
        isDisabled={(v) => !v.available}
        selected={selection.vehicleId}
        onSelect={(vehicleId) => onChange({ ...selection, vehicleId })}
        footnote="Vehicles booked in this window (including the turnaround time), in maintenance or too small are greyed out."
        emptyText="No vehicle is free for this trip window. Show all vehicles to see why."
      />

      <ChoiceCard<DriverCandidate>
        title="2. Choose a driver"
        subtitle={countLabel(freeCount(candidates.drivers), candidates.drivers.length, 'drivers', driverShow)}
        filter={<FilterSelect label="Filter drivers" value={driverShow} onChange={setDriverShow} options={showOptions('drivers')} />}
        name="driver"
        mainHeader="Driver"
        renderMain={(d) => (
          <div className="flex items-center gap-2.5">
            <InitialsAvatar initials={d.initials} size={32} tone="surface" />
            <div className="flex flex-col gap-px">
              <span className="text-sm font-medium">
                {d.name}
                <CurrentTag show={current?.driverUserId === d.id} />
              </span>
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
        rows={freeOnly(candidates.drivers, driverShow)}
        getKey={(d) => d.id}
        isDisabled={(d) => !d.available}
        selected={selection.driverUserId}
        onSelect={(driverUserId) => onChange({ ...selection, driverUserId })}
        emptyText="No driver with a valid licence for this vehicle type is free in the trip window. Show all drivers to see why."
      />

      <ChoiceCard<MechanicCandidate>
        title="3. Choose a mechanic"
        subtitle={`Covers breakdowns and repairs on this route · ${countLabel(freeCount(candidates.mechanics), candidates.mechanics.length, 'mechanics', mechanicShow)}`}
        filter={<FilterSelect label="Filter mechanics" value={mechanicShow} onChange={setMechanicShow} options={showOptions('mechanics')} />}
        name="mechanic"
        mainHeader="Mechanic"
        renderMain={(m) => (
          <div className="flex items-center gap-2.5">
            <InitialsAvatar initials={m.initials} size={32} tone="surface" />
            <div className="flex flex-col gap-px">
              <span className="text-sm font-medium">
                {m.name}
                <CurrentTag show={current?.mechanicUserId === m.id} />
              </span>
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
        rows={freeOnly(candidates.mechanics, mechanicShow)}
        getKey={(m) => m.id}
        isDisabled={(m) => !m.available}
        selected={selection.mechanicUserId}
        onSelect={(mechanicUserId) => onChange({ ...selection, mechanicUserId })}
        footnote="A mechanic can cover a limited number of trips at the same time."
        emptyText="No mechanic is free in the trip window. Show all mechanics to see why."
      />
    </>
  )
}
