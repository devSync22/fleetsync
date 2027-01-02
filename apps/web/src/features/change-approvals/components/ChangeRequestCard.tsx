import { ArrowRight } from 'lucide-react'
import { InitialsAvatar } from '@/components/shared/InitialsAvatar'
import { StatusBadge } from '@/components/shared/StatusBadge'
import { Button } from '@/components/ui/button'
import { cn, initialsOf } from '@/lib/utils'
import type { ChangeRequest } from '../types'
import { ValueBox } from './ValueBox'

type ChangeRequestCardProps = {
  request: ChangeRequest
  /** Opened from a dashboard "Review" link: outlined so it's easy to find. */
  highlighted: boolean
  approving: boolean
  onApprove: () => void
  onReject: () => void
}

/**
 * One request on Change approvals (91:2138): who, and which field changes from what to what.
 * The frame also shows the user's role, their reason, proof documents and the reviewer's name;
 * the API doesn't return those yet, so they are left out.
 */
export function ChangeRequestCard({ request: r, highlighted, approving, onApprove, onReject }: ChangeRequestCardProps) {
  const pending = r.status === 'pending'

  return (
    <article
      id={r.requestId}
      aria-label={`${r.userName}, ${r.changes.map((c) => c.field).join(', ')}`}
      className={cn('scroll-mt-6 overflow-hidden rounded-xl border bg-card', highlighted && 'border-brand ring-3 ring-ring/30')}
    >
      <header className="flex flex-wrap items-center gap-3 border-b px-5 py-3.5">
        <InitialsAvatar initials={initialsOf(r.userName)} tone="accent" />
        <div className="flex min-w-0 flex-1 flex-col">
          <span className="text-sm font-semibold">{r.userName}</span>
          <span className="text-xs text-muted-foreground">
            {r.userEmail} · Requested {r.submittedAt}
          </span>
        </div>
        {pending ? (
          <div className="flex items-center gap-2">
            <Button type="button" variant="outline" size="sm" onClick={onReject} disabled={approving}>
              Reject
            </Button>
            <Button type="button" size="sm" onClick={onApprove} disabled={approving}>
              {approving ? 'Approving…' : 'Approve'}
            </Button>
          </div>
        ) : (
          <div className="flex flex-col items-end gap-1">
            <StatusBadge status={r.status} />
            <span className="text-xs text-muted-foreground">
              {r.decidedAt}
            </span>
          </div>
        )}
      </header>

      <dl className="flex flex-col gap-3 px-5 py-4 text-[13px]">
        {r.changes.map((change) => (
          <div key={change.field} className="grid items-center gap-3 md:grid-cols-[180px_minmax(0,1fr)]">
            <dt className="font-medium">{change.field}</dt>
            <dd className="flex items-center gap-3">
              <ValueBox label="Current" value={change.current} tone="old" mono={change.mono} />
              <ArrowRight className="size-4 shrink-0 text-muted-foreground" aria-label="changes to" />
              <ValueBox label="New" value={change.proposed} tone="new" mono={change.mono} />
            </dd>
          </div>
        ))}
        {r.rejectReason && (
          <div className="grid gap-3 md:grid-cols-[180px_minmax(0,1fr)]">
            <dt className="font-medium">Rejection reason</dt>
            <dd>{r.rejectReason}</dd>
          </div>
        )}
      </dl>
    </article>
  )
}
