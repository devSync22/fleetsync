import type { ReactNode } from 'react'
import { Lock } from 'lucide-react'
import { Link } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { StatusBadge } from '@/components/shared/StatusBadge'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
import { useAuditEvent } from '../hooks/useAuditEvent'
import { categoryLongNames } from '../labels'

function Row({ label, children, mono = false }: { label: string; children: ReactNode; mono?: boolean }) {
  return (
    <div className="grid grid-cols-[110px_minmax(0,1fr)] gap-3 text-[13px]">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className={cn('break-words', mono && 'font-mono')}>{children}</dd>
    </div>
  )
}

type EventDetailsPanelProps = {
  eventId: string
  /** "All events for this record": searches the log for the record. */
  onShowRecordEvents: (record: string) => void
  /** Where "View user" goes: the admin's User accounts or the owner's User profiles. */
  userPagePath: string
}

/**
 * "Event details" side panel: the full, read-only record of one audit event.
 * The frame's before/after "Changes", device and session rows are left out: the API records a
 * free-text "Details" line and the IP address instead.
 */
export function EventDetailsPanel({ eventId, onShowRecordEvents, userPagePath }: EventDetailsPanelProps) {
  const { state } = useAuditEvent(eventId)
  const e = state.status === 'success' ? state.data : null

  return (
    <section className="overflow-hidden rounded-xl border bg-card" aria-label="Event details">
      <header className="flex items-start justify-between gap-3 border-b px-5 py-4">
        <div className="flex flex-col gap-0.5">
          <h2 className="text-base leading-6 font-semibold">Event details</h2>
          <span className="font-mono text-xs text-muted-foreground">{eventId}</span>
        </div>
        <span className="flex items-center gap-1 rounded-md bg-secondary px-2 py-1 text-xs text-muted-foreground">
          <Lock className="size-3" aria-hidden />
          Read only
        </span>
      </header>

      {state.status === 'loading' && (
        <div className="flex flex-col gap-3 p-5" aria-busy="true" aria-label="Loading event">
          <Skeleton className="h-6 w-40" />
          <Skeleton className="h-40 w-full" />
        </div>
      )}
      {state.status === 'error' && (
        <div className="p-5">
          <Banner tone="danger" title="Couldn’t load the event" message={state.error.message} />
        </div>
      )}

      {e && (
        <div className="flex flex-col gap-4 px-5 py-5">
          <div className="flex flex-col items-start gap-2">
            <h3 className="text-base font-semibold">{e.action}</h3>
            <StatusBadge status={e.result} />
          </div>
          <dl className="flex flex-col gap-3">
            <Row label="When">{new Date(e.at).toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit' })}</Row>
            <Row label="Done by">{`${e.userName} (${e.userRole})`}</Row>
            {e.recordLabel && <Row label="Account">{e.recordLabel}</Row>}
            <Row label="Record" mono>
              {e.record}
            </Row>
            <Row label="Module">{categoryLongNames[e.category]}</Row>
          </dl>

          <dl className="flex flex-col gap-3">
            {e.details && <Row label="Details">{e.details}</Row>}
            <Row label="IP address" mono>
              {e.ipAddress ?? '—'}
            </Row>
          </dl>

          <div className="flex flex-wrap gap-4 text-[13px] font-semibold text-brand">
            {(e.recordUserId ?? e.userId) && (
              <Link to={`${userPagePath}?user=${e.recordUserId ?? e.userId}`} className="hover:underline">
                View user
              </Link>
            )}
            <button type="button" onClick={() => onShowRecordEvents(e.record)} className="hover:underline">
              All events for this record
            </button>
          </div>
        </div>
      )}
    </section>
  )
}
