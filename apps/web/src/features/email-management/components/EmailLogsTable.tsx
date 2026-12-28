import { ListCell } from '@/components/shared/ListCell'
import { Button } from '@/components/ui/button'
import { shortDateTime } from '@/lib/localTime'
import { canCancelEmail, canRetryEmail } from '../emailStatuses'
import type { EmailLogSummary } from '../types'
import { EmailStatusBadge } from './EmailStatusBadge'

const cell = 'px-3 py-3 first:pl-5 last:pr-5 xl:px-4'
const headCell =
  'px-3 py-2.5 text-[11px] font-semibold tracking-[0.04em] whitespace-nowrap text-muted-foreground uppercase first:pl-5 last:pr-5 xl:px-4'
const wideOnly = 'hidden xl:table-cell'

type EmailLogsTableProps = {
  items: EmailLogSummary[]
  busyLogId: string | null
  onInspect: (id: string) => void
  onRetry: (item: EmailLogSummary) => void
  onCancel: (item: EmailLogSummary) => void
}

function recipientSecondary(item: EmailLogSummary): string {
  const parts: string[] = []
  if (item.to.length > 1) parts.push(`+${item.to.length - 1} To`)
  if (item.ccCount > 0) parts.push(`${item.ccCount} CC`)
  if (item.bccCount > 0) parts.push(`${item.bccCount} BCC`)
  if (item.attachmentCount > 0) {
    parts.push(`${item.attachmentCount} attachment${item.attachmentCount === 1 ? '' : 's'}`)
  }
  return parts.join(' · ') || 'Direct recipient'
}

function attemptSecondary(item: EmailLogSummary): string {
  if (item.lastErrorCode) return item.lastErrorCode
  if (item.nextRetryAt) return `Next ${shortDateTime(item.nextRetryAt)}`
  return item.sentAt ? 'Delivered' : 'Pending dispatch'
}

export function EmailLogsTable({
  items,
  busyLogId,
  onInspect,
  onRetry,
  onCancel,
}: EmailLogsTableProps) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-left text-[13px]">
        <thead className="border-b bg-background">
          <tr>
            <th scope="col" className={headCell}>Recipient</th>
            <th scope="col" className={headCell}>Subject &amp; source</th>
            <th scope="col" className={`${headCell} ${wideOnly}`}>Attempts</th>
            <th scope="col" className={headCell}>Timestamp</th>
            <th scope="col" className={headCell}>Status</th>
            <th scope="col" className={`${headCell} text-right`}>Actions</th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => {
            const firstRecipient = item.to[0]
            const recipientPrimary = firstRecipient
              ? firstRecipient.displayName
                ? `${firstRecipient.displayName} (${firstRecipient.email})`
                : firstRecipient.email
              : 'No direct To recipient'
            const isBusy = busyLogId === item.id
            const correlation =
              item.correlationType && item.correlationId
                ? `${item.correlationType} · ${item.correlationId}`
                : item.correlationType || item.correlationId
            const subjectSecondary = correlation
              ? `${item.sourceModule} · ${correlation}`
              : item.sourceModule

            return (
              <tr key={item.id} className="border-b transition-colors last:border-b-0 hover:bg-secondary/50">
                <td className={`${cell} max-w-[240px]`}>
                  <div className="flex flex-col gap-[3px]">
                    <p className="truncate text-[13px] leading-[18px] font-medium" title={recipientPrimary}>
                      {recipientPrimary}
                    </p>
                    <p className="truncate text-xs leading-4 text-muted-foreground">{recipientSecondary(item)}</p>
                  </div>
                </td>
                <td className={`${cell} max-w-[300px]`}>
                  <div className="flex flex-col gap-[3px]">
                    <button
                      type="button"
                      onClick={() => onInspect(item.id)}
                      className="truncate text-left text-[13px] leading-[18px] font-medium text-foreground hover:text-brand hover:underline"
                      title={item.subject}
                    >
                      {item.subject}
                    </button>
                    <p className="truncate text-xs leading-4 text-muted-foreground">{subjectSecondary}</p>
                  </div>
                </td>
                <td className={`${cell} ${wideOnly}`}>
                  <ListCell
                    mono
                    primary={`${item.attemptCount} / ${item.maxAttempts}`}
                    secondary={attemptSecondary(item)}
                  />
                </td>
                <td className={cell}>
                  <ListCell
                    mono
                    primary={shortDateTime(item.sentAt ?? item.createdAt)}
                    secondary={item.sentAt ? 'Sent' : 'Queued'}
                  />
                </td>
                <td className={cell}>
                  <EmailStatusBadge status={item.status} />
                </td>
                <td className={`${cell} text-right`}>
                  <div className="inline-flex items-center justify-end gap-2">
                    {canRetryEmail(item.status) && (
                      <Button
                        type="button"
                        size="sm"
                        disabled={isBusy}
                        onClick={() => onRetry(item)}
                      >
                        {isBusy ? 'Retrying…' : 'Retry'}
                      </Button>
                    )}
                    {canCancelEmail(item.status) && (
                      <Button
                        type="button"
                        size="sm"
                        variant="destructive"
                        disabled={isBusy}
                        onClick={() => onCancel(item)}
                      >
                        {isBusy ? 'Cancelling…' : 'Cancel'}
                      </Button>
                    )}
                    <Button
                      type="button"
                      size="sm"
                      variant="outline"
                      onClick={() => onInspect(item.id)}
                    >
                      View
                    </Button>
                  </div>
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
