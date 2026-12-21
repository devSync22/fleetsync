import type { ReactNode } from 'react'
import { Bell, Check, Circle, X } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { SectionCard } from '@/components/shared/SectionCard'
import { Button } from '@/components/ui/button'
import { Textarea } from '@/components/ui/textarea'
import type { ApiError } from '@/services/apiClient'
import { canDrive } from '../services/tripLabels'
import type { AssignmentChange, DriverCandidate, MechanicCandidate, VehicleCandidate } from '../types'

/** The API's limit on a reassignment reason. */
export const REASON_MAX_LENGTH = 500

type CheckState = 'ok' | 'fail' | 'todo'

function CheckLine({ state, children }: { state: CheckState; children: string }) {
  const Icon = state === 'ok' ? Check : state === 'fail' ? X : Circle
  return (
    <li className="flex items-center gap-2 text-[13px]">
      <Icon
        className={state === 'ok' ? 'size-4 text-success' : state === 'fail' ? 'size-4 text-danger' : 'size-4 text-faint'}
        aria-hidden
      />
      <span className={state === 'todo' ? 'text-muted-foreground' : state === 'fail' ? 'text-danger' : undefined}>{children}</span>
    </li>
  )
}

/** The new value, with the old one in grey under a "Before" label when it changed (never struck through). */
function ChangeRow({ label, now, before, mono }: { label: string; now: ReactNode; before: string | null; mono?: boolean }) {
  return (
    <div className="flex flex-col gap-0.5">
      <div className="flex items-baseline justify-between gap-3 text-[13px]">
        <dt className="text-muted-foreground">{label}</dt>
        <dd className={mono ? 'text-right font-mono font-medium' : 'text-right font-medium'}>{now}</dd>
      </div>
      {before && <p className="text-right text-xs text-faint">Before: {before}</p>}
    </div>
  )
}

type ChangeSummaryCardProps = {
  trip: AssignmentChange
  vehicle: VehicleCandidate | null
  driver: DriverCandidate | null
  mechanic: MechanicCandidate | null
  /** "23 Oct, 09:00 – 14:00" when new times are being checked, else null. */
  newWindow: string | null
  reason: string
  onReasonChange: (reason: string) => void
  pending: boolean
  error: ApiError | null
  onSave: () => void
  onCancel: () => void
}

/** Right-hand summary on Change assignment: what changes, the checks, the reason and Save. */
export function ChangeSummaryCard(props: ChangeSummaryCardProps) {
  const { trip, vehicle, driver, mechanic, newWindow, reason, onReasonChange, pending, error, onSave, onCancel } = props
  const isDraft = trip.status === 'draft'
  const { current, currentNames } = trip

  const changedVehicle = vehicle !== null && vehicle.id !== current.vehicleId
  const changedDriver = driver !== null && driver.id !== current.driverUserId
  const changedMechanic = mechanic !== null && mechanic.id !== current.mechanicUserId
  const changed = isDraft || changedVehicle || changedDriver || changedMechanic || newWindow !== null

  const capacity: CheckState = !vehicle ? 'todo' : vehicle.capacityTonnes >= trip.weightTonnes ? 'ok' : 'fail'
  const licence: CheckState = !vehicle || !driver ? 'todo' : canDrive(driver.licenceClass, vehicle.vehicleType) ? 'ok' : 'fail'
  const allChosen = Boolean(vehicle && driver && mechanic)
  const allFree = Boolean(vehicle?.available && driver?.available && mechanic?.available)
  const needsReason = !isDraft
  const reasonOk = !needsReason || reason.trim().length > 0
  const ready = changed && allChosen && allFree && capacity === 'ok' && licence === 'ok' && reasonOk
  /** Why Save is disabled, so the coordinator isn't left guessing. */
  const blocker = !changed
    ? 'Pick a different vehicle, driver or mechanic, or check new times, to save.'
    : !allChosen
      ? 'Choose a vehicle, a driver and a mechanic to save.'
      : !allFree || capacity !== 'ok' || licence !== 'ok'
        ? 'Fix the checks above to save.'
        : !reasonOk
          ? 'Give a reason for the change to save.'
          : null

  const notChosen = <span className="font-normal text-faint">Not chosen</span>
  const before = (didChange: boolean, name: string | null) => (didChange && !isDraft ? name : null)

  return (
    <SectionCard title={isDraft ? 'Assign the trip' : 'Change summary'} subtitle="Check before saving">
      <div className="flex flex-col gap-3.5 px-5 py-[18px]">
        <dl className="flex flex-col gap-3">
          <ChangeRow label="Vehicle" mono={Boolean(vehicle)} now={vehicle?.plate ?? notChosen} before={before(changedVehicle, currentNames.vehicle)} />
          <ChangeRow label="Driver" now={driver?.name ?? notChosen} before={before(changedDriver, currentNames.driver)} />
          <ChangeRow label="Mechanic" now={mechanic?.name ?? notChosen} before={before(changedMechanic, currentNames.mechanic)} />
          <ChangeRow label="Trip window" now={newWindow ?? trip.tripWindow} before={newWindow ? trip.tripWindow : null} />
        </dl>
        <div className="h-px bg-border" />
        <ul className="flex flex-col gap-2">
          <CheckLine state={capacity}>
            {capacity === 'fail' ? `Vehicle capacity is below ${trip.weightTonnes} t` : `Vehicle capacity covers ${trip.weightTonnes} t`}
          </CheckLine>
          <CheckLine state={licence}>
            {licence === 'fail' ? 'The driver’s licence doesn’t cover this vehicle' : 'Driver’s licence covers the vehicle'}
          </CheckLine>
          <CheckLine state={allChosen ? (allFree ? 'ok' : 'fail') : 'todo'}>Vehicle, driver and mechanic are free for the window</CheckLine>
        </ul>

        {needsReason && (
          <div className="flex flex-col gap-1.5">
            <label htmlFor="change-reason" className="text-[13px] font-medium">
              Reason for the change <span className="text-danger">*</span>
            </label>
            <Textarea
              id="change-reason"
              value={reason}
              onChange={(event) => onReasonChange(event.target.value)}
              maxLength={REASON_MAX_LENGTH}
              placeholder="E.g. the driver is sick. The old and new driver and mechanic see this."
              className="h-[88px]"
            />
          </div>
        )}

        <p className="flex items-start gap-2.5 rounded-lg bg-info-soft px-3 py-2.5 text-xs leading-[18px] text-info">
          <Bell className="mt-px size-4 shrink-0" aria-hidden />
          {isDraft
            ? 'The driver, mechanic and customer get a notification as soon as you assign the trip.'
            : 'Anyone added or removed gets a notification, and the trip’s activity keeps the history.'}
        </p>
        {error && <Banner tone="danger" title={isDraft ? 'Couldn’t assign the trip' : 'Couldn’t save the change'} message={error.message} />}
        {blocker && !pending && <p className="text-xs text-muted-foreground">{blocker}</p>}
        <div className="flex flex-col gap-2">
          <Button type="button" className="w-full" onClick={onSave} disabled={!ready || pending}>
            {pending ? 'Saving…' : isDraft ? 'Assign trip' : 'Save changes'}
          </Button>
          <Button type="button" variant="ghost" className="w-full text-brand hover:text-brand" onClick={onCancel}>
            Cancel
          </Button>
        </div>
      </div>
    </SectionCard>
  )
}
