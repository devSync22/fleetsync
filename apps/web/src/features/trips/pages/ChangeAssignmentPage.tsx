import { useState } from 'react'
import { Lock, SearchX } from 'lucide-react'
import { Link, useNavigate, useParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { Breadcrumbs } from '@/components/shared/Breadcrumbs'
import { EmptyState } from '@/components/shared/EmptyState'
import { PageHeader } from '@/components/shared/PageHeader'
import { SectionCard } from '@/components/shared/SectionCard'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { TextField } from '@/components/shared/TextField'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useAction } from '@/hooks/useAction'
import { fromLocalInput, toLocalInput } from '@/lib/localTime'
import { CandidateChoices, type CandidateSelection } from '../components/CandidateChoices'
import { ChangeSummaryCard } from '../components/ChangeSummaryCard'
import { useAssignmentChange, useChangeCandidates } from '../hooks/useAssignmentChange'
import { saveAssignment } from '../services/tripAssignmentApi'
import { windowLabel } from '../services/tripLabels'
import type { AssignmentChange, TripWindowChange } from '../types'

const TRIPS_PATH = '/coordinator/trips'

/** Shown once on Trip details after a save; read from the navigation state. */
export type AssignmentSavedState = { assignmentSaved: 'assigned' | 'changed' }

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

/**
 * Change assignment (no Figma frame of its own; it follows Create trip 124:4326). Reached from the Assignment card on
 * Trip details: assigns a draft, or swaps the vehicle, driver or mechanic and moves the times before the driver starts.
 */
export function ChangeAssignmentPage() {
  const { tripId = '' } = useParams()
  const { state, retry } = useAssignmentChange(tripId)
  const detailsPath = `${TRIPS_PATH}/${tripId}`

  if (state.status === 'loading') {
    return (
      <div aria-busy="true" aria-label="Loading trip" className="flex flex-col gap-6">
        <Skeleton className="h-3 w-48 rounded-full" />
        <Skeleton className="h-8 w-72 rounded-full" />
        <Skeleton className="h-[86px] w-full rounded-xl" />
        <TableSkeleton rows={4} />
      </div>
    )
  }

  if (state.status === 'error') {
    if (state.error.status === 404) {
      return (
        <EmptyState
          className="mx-auto mt-10 w-[360px]"
          icon={SearchX}
          tone="accent"
          title="Trip not found"
          description={state.error.message}
          action={
            <Button asChild variant="outline">
              <Link to={TRIPS_PATH}>Back to trips</Link>
            </Button>
          }
        />
      )
    }
    return <RetryBanner title="Couldn’t load the trip" message={state.error.message} onRetry={retry} />
  }

  const trip = state.data
  if (!trip.canChange) {
    return (
      <EmptyState
        className="mx-auto mt-10 w-[380px]"
        icon={Lock}
        tone="pending"
        title={`${trip.tripId} can’t be changed now`}
        description="The vehicle, driver, mechanic and times can only be changed before the driver starts the trip."
        action={
          <Button asChild variant="outline">
            <Link to={detailsPath}>Back to the trip</Link>
          </Button>
        }
      />
    )
  }

  return <ChangeAssignmentForm key={trip.tripId} trip={trip} />
}

/** "23 Oct, 09:00" style inputs for the new times; "Check availability" loads the tables again for them. */
function TripWindowCard({
  trip,
  applied,
  onApply,
}: {
  trip: AssignmentChange
  applied: TripWindowChange | null
  onApply: (window: TripWindowChange | null) => void
}) {
  const [editing, setEditing] = useState(applied !== null)
  const [start, setStart] = useState(toLocalInput(applied?.plannedStart ?? trip.plannedStart))
  const [end, setEnd] = useState(toLocalInput(applied?.plannedEnd ?? trip.plannedEnd))

  const startIso = start ? fromLocalInput(start) : ''
  const endIso = end ? fromLocalInput(end) : ''
  const endBeforeStart = Boolean(startIso && endIso) && new Date(endIso) <= new Date(startIso)
  const tooLong = !endBeforeStart && Boolean(startIso && endIso) && new Date(endIso).getTime() - new Date(startIso).getTime() > 7 * 24 * 3_600_000
  const unchanged = startIso === new Date(trip.plannedStart).toISOString() && endIso === new Date(trip.plannedEnd).toISOString()
  const sameAsApplied = applied !== null && startIso === applied.plannedStart && endIso === applied.plannedEnd
  const canCheck = Boolean(startIso && endIso) && !endBeforeStart && !tooLong && !sameAsApplied && !(unchanged && applied === null)

  function check() {
    onApply(unchanged ? null : { plannedStart: startIso, plannedEnd: endIso })
  }

  function reset() {
    setEditing(false)
    setStart(toLocalInput(trip.plannedStart))
    setEnd(toLocalInput(trip.plannedEnd))
    onApply(null)
  }

  return (
    <SectionCard
      title="Trip window"
      subtitle={applied ? `Showing who is free for ${windowLabel(applied.plannedStart, applied.plannedEnd)}` : trip.tripWindow}
      action={
        editing ? (
          <Button type="button" variant="ghost" size="sm" className="text-brand hover:text-brand" onClick={reset}>
            Keep the planned times
          </Button>
        ) : (
          <Button type="button" variant="outline" size="sm" onClick={() => setEditing(true)}>
            Change times
          </Button>
        )
      }
    >
      {editing && (
        <div className="flex flex-wrap items-end gap-3 px-5 py-4">
          <TextField
            label="Planned start"
            type="datetime-local"
            value={start}
            onChange={(event) => setStart(event.target.value)}
            className="w-[220px]"
          />
          <TextField
            label="Planned end"
            type="datetime-local"
            value={end}
            onChange={(event) => setEnd(event.target.value)}
            invalid={endBeforeStart || tooLong}
            helperText={endBeforeStart ? 'Must be after the start' : tooLong ? 'A trip can’t be longer than 7 days' : undefined}
            className="w-[220px]"
          />
          <Button type="button" variant="outline" onClick={check} disabled={!canCheck} className="mb-px">
            Check availability
          </Button>
          {canCheck && (
            <p className="basis-full text-xs text-pending">
              Click Check availability to use these times. The tables and Save still use the{' '}
              {applied ? 'last checked' : 'planned'} times.
            </p>
          )}
        </div>
      )}
    </SectionCard>
  )
}

function ChangeAssignmentForm({ trip }: { trip: AssignmentChange }) {
  const navigate = useNavigate()
  const detailsPath = `${TRIPS_PATH}/${trip.tripId}`
  const isDraft = trip.status === 'draft'
  const [newTimes, setNewTimes] = useState<TripWindowChange | null>(null)
  const [selection, setSelection] = useState<CandidateSelection>(trip.current)
  const [reason, setReason] = useState('')
  const { state, retry } = useChangeCandidates(trip.tripId, newTimes)
  const { run, pending, error } = useAction(saveAssignment)

  const candidates = state.status === 'success' ? state.data : null
  const vehicle = candidates?.vehicles.find((v) => v.id === selection.vehicleId) ?? null
  const driver = candidates?.drivers.find((d) => d.id === selection.driverUserId) ?? null
  const mechanic = candidates?.mechanics.find((m) => m.id === selection.mechanicUserId) ?? null

  async function save() {
    const { vehicleId, driverUserId, mechanicUserId } = selection
    if (!vehicleId || !driverUserId || !mechanicUserId) return
    const saved = await run(trip.tripId, { vehicleId, driverUserId, mechanicUserId, window: newTimes, reason })
    if (saved) {
      const notice: AssignmentSavedState = { assignmentSaved: isDraft ? 'assigned' : 'changed' }
      navigate(detailsPath, { state: notice })
    }
  }

  return (
    <div className="flex flex-col gap-6">
      <Breadcrumbs
        items={[
          { label: 'Trips', to: TRIPS_PATH },
          { label: trip.tripId, mono: true, to: detailsPath },
          { label: isDraft ? 'Assign trip' : 'Change assignment' },
        ]}
      />
      <PageHeader
        title={isDraft ? `Assign ${trip.tripId}` : 'Change assignment'}
        description={`${trip.customerName} · ${trip.route} · ${trip.weightTonnes} t. Only vehicles and staff free for the whole trip window can be chosen; the trip’s own team counts as free.`}
      />

      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_380px]">
        <div className="flex min-w-0 flex-col gap-5">
          <TripWindowCard trip={trip} applied={newTimes} onApply={setNewTimes} />
          {state.status === 'loading' && (
            <div aria-busy="true" aria-label="Loading free vehicles and staff">
              <TableSkeleton rows={4} />
            </div>
          )}
          {state.status === 'error' && (
            <RetryBanner title="Couldn’t load free vehicles and staff" message={state.error.message} onRetry={retry} />
          )}
          {candidates && (
            <CandidateChoices
              candidates={candidates}
              vehicleTypeLabel={trip.vehicleTypeLabel}
              selection={selection}
              onChange={setSelection}
              current={trip.current}
            />
          )}
        </div>

        <div className="xl:sticky xl:top-6">
          <ChangeSummaryCard
            trip={trip}
            vehicle={vehicle}
            driver={driver}
            mechanic={mechanic}
            newWindow={newTimes ? windowLabel(newTimes.plannedStart, newTimes.plannedEnd) : null}
            reason={reason}
            onReasonChange={setReason}
            pending={pending}
            error={error}
            onSave={save}
            onCancel={() => navigate(detailsPath)}
          />
        </div>
      </div>
    </div>
  )
}
