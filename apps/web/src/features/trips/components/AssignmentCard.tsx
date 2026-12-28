import type { ReactNode } from 'react'
import { Truck } from 'lucide-react'
import { Link } from 'react-router'
import { InfoNote } from '@/components/shared/InfoNote'
import { InitialsAvatar } from '@/components/shared/InitialsAvatar'
import { SectionCard } from '@/components/shared/SectionCard'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'
import type { TripDetail } from '../types'

type RowProps = {
  media: ReactNode
  title: string | null
  subtitle: string
  mono?: boolean
  /** Link to Change assignment, or null when the trip can't be changed any more. */
  changeTo: string | null
}

function AssignmentRow({ media, title, subtitle, mono, changeTo }: RowProps) {
  return (
    <li className="flex items-center gap-3 border-b px-5 py-3">
      {media}
      <div className="flex min-w-0 flex-1 flex-col gap-px">
        {title ? (
          <p className={cn('text-sm font-medium', mono && 'font-mono')}>{title}</p>
        ) : (
          <p className="text-sm text-faint">Not assigned yet</p>
        )}
        <p className="text-xs text-muted-foreground">{subtitle}</p>
      </div>
      {changeTo && title && (
        <Button asChild variant="outline" size="sm">
          <Link to={changeTo}>Change</Link>
        </Button>
      )}
    </li>
  )
}

const join = (...parts: (string | null | undefined)[]) => parts.filter(Boolean).join(' · ')

/** Vehicle, driver and mechanic on the trip, each changeable until the driver starts (a draft gets "Assign"). */
export function AssignmentCard({ trip }: { trip: TripDetail }) {
  const changeTo = trip.canChange ? `/coordinator/trips/${trip.tripId}/assignment` : null
  const isDraft = trip.status === 'draft'
  return (
    <SectionCard
      title="Assignment"
      subtitle={
        trip.canChange
          ? 'Change the vehicle, driver or mechanic, or move the times, until the driver starts the trip'
          : 'The team can’t be changed once the driver has started the trip'
      }
      action={
        changeTo && isDraft ? (
          <Button asChild size="sm">
            <Link to={changeTo}>Assign</Link>
          </Button>
        ) : undefined
      }
    >
      <ul>
        <AssignmentRow
          media={
            <span className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-secondary">
              <Truck className="size-[18px]" aria-hidden />
            </span>
          }
          title={trip.vehicle?.plate ?? null}
          subtitle={join('Vehicle', trip.vehicle?.description)}
          mono
          changeTo={changeTo}
        />
        <AssignmentRow
          media={<InitialsAvatar initials={trip.driver?.initials ?? '—'} />}
          title={trip.driver?.name ?? null}
          subtitle={join('Driver', trip.driver?.code, trip.driver?.licence)}
          changeTo={changeTo}
        />
        <AssignmentRow
          media={<InitialsAvatar initials={trip.mechanic?.initials ?? '—'} />}
          title={trip.mechanic?.name ?? null}
          subtitle={join('Mechanic', trip.mechanic?.code, trip.mechanic?.workshop)}
          changeTo={changeTo}
        />
      </ul>
      <InfoNote className="px-5 py-3">Only free vehicles and staff are offered. Anyone added or removed gets a notification.</InfoNote>
    </SectionCard>
  )
}
