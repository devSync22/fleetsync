import { useCallback, useState, type ReactNode } from 'react'
import { Paperclip, X } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { InfoNote } from '@/components/shared/InfoNote'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogTitle,
} from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { useAction } from '@/hooks/useAction'
import { useAsyncData } from '@/hooks/useAsyncData'
import { longDateTime } from '@/lib/localTime'
import { cn } from '@/lib/utils'
import {
  canCancelEmail,
  canRetryEmail,
  formatBytes,
  formatRecipientList,
} from '../emailStatuses'
import { cancelEmail, getEmailLog, retryEmail } from '../services/emailApi'
import { EmailStatusBadge } from './EmailStatusBadge'

type EmailDetailDialogProps = {
  emailId: string | null
  open: boolean
  onClose: () => void
  onMutated: (message: string) => void
}

function DetailRow({
  label,
  children,
  mono = false,
}: {
  label: string
  children: ReactNode
  mono?: boolean
}) {
  return (
    <div className="flex items-start justify-between gap-4 text-[13px]">
      <dt className="shrink-0 whitespace-nowrap text-muted-foreground">{label}</dt>
      <dd className={cn('min-w-0 break-all text-right font-medium', mono && 'font-mono')}>
        {children}
      </dd>
    </div>
  )
}

export function EmailDetailDialog({
  emailId,
  open,
  onClose,
  onMutated,
}: EmailDetailDialogProps) {
  const [bodyMode, setBodyMode] = useState<'text' | 'html'>('text')

  const load = useCallback(() => {
    if (!emailId || !open) return Promise.resolve(null)
    return getEmailLog(emailId)
  }, [emailId, open])

  const { state, retry: refetchDetail } = useAsyncData(load)
  const retryAction = useAction(retryEmail)
  const cancelAction = useAction(cancelEmail)

  const detail = state.status === 'success' ? state.data : null
  const pending = retryAction.pending || cancelAction.pending
  const actionError = retryAction.error ?? cancelAction.error

  async function handleRetry() {
    if (!detail) return
    const updated = await retryAction.run(detail.id)
    if (!updated) return
    refetchDetail()
    onMutated(`Queued "${detail.subject}" for another delivery attempt.`)
  }

  async function handleCancel() {
    if (!detail) return
    const ok = await cancelAction.run(detail.id)
    if (ok === null) return
    refetchDetail()
    onMutated(`Cancelled queued email "${detail.subject}".`)
  }

  const fromLabel = detail
    ? detail.fromName
      ? `${detail.fromName} <${detail.fromAddress}>`
      : detail.fromAddress
    : ''

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent className="max-w-[740px]" onOpenAutoFocus={(event) => event.preventDefault()}>
        <div className="flex items-start gap-3 border-b px-6 pt-5 pb-4">
          <div className="flex min-w-0 flex-1 flex-col gap-1">
            <div className="flex flex-wrap items-center gap-2.5">
              <DialogTitle className="text-lg leading-6">
                {detail ? detail.subject : 'Email delivery details'}
              </DialogTitle>
              {detail && <EmailStatusBadge status={detail.status} />}
            </div>
            <DialogDescription className="font-mono text-xs">
              {emailId ?? 'Inspect delivery metadata, attempts, and provider response'}
            </DialogDescription>
          </div>
          <DialogClose
            disabled={pending}
            className="rounded-md p-1 text-muted-foreground hover:bg-secondary hover:text-foreground"
            aria-label="Close"
          >
            <X className="size-5" />
          </DialogClose>
        </div>

        <div className="flex max-h-[70vh] flex-col gap-5 overflow-y-auto px-6 py-5">
          {state.status === 'loading' && (
            <div className="flex flex-col gap-3" aria-busy="true" aria-label="Loading email detail">
              <Skeleton className="h-4 w-2/3" />
              <Skeleton className="h-4 w-1/2" />
              <Skeleton className="h-24 w-full" />
            </div>
          )}

          {state.status === 'error' && (
            <Banner
              tone="danger"
              title="Couldn’t load email details"
              message={state.error.message}
              action={
                <Button type="button" variant="outline" size="sm" onClick={refetchDetail}>
                  Try again
                </Button>
              }
            />
          )}

          {detail && (
            <>
              {(detail.lastErrorCode || detail.lastErrorMessage) && (
                <Banner
                  tone="danger"
                  title={detail.lastErrorCode ? `Error · ${detail.lastErrorCode}` : 'Delivery error'}
                  message={detail.lastErrorMessage ?? 'No error message was returned by the mail transport.'}
                  className="break-words [overflow-wrap:anywhere]"
                />
              )}

              {actionError && (
                <Banner
                  tone="danger"
                  title={actionError.title}
                  message={actionError.detail}
                  className="break-words [overflow-wrap:anywhere]"
                />
              )}

              <div className="grid gap-5 md:grid-cols-2">
                <dl className="flex min-w-0 flex-col gap-3 rounded-xl border bg-background p-4">
                  <DetailRow label="To">{formatRecipientList(detail.to)}</DetailRow>
                  {detail.cc.length > 0 && <DetailRow label="CC">{formatRecipientList(detail.cc)}</DetailRow>}
                  {detail.bcc.length > 0 && <DetailRow label="BCC">{formatRecipientList(detail.bcc)}</DetailRow>}
                  <DetailRow label="From">{fromLabel}</DetailRow>
                  {detail.replyToAddress && <DetailRow label="Reply-To">{detail.replyToAddress}</DetailRow>}
                  <DetailRow label="Source">{detail.sourceModule}</DetailRow>
                  {detail.templateKey && (
                    <DetailRow label="Template" mono>
                      {detail.templateKey}
                    </DetailRow>
                  )}
                  {(detail.correlationType || detail.correlationId) && (
                    <DetailRow label="Correlation" mono>
                      {[detail.correlationType, detail.correlationId].filter(Boolean).join(' · ')}
                    </DetailRow>
                  )}
                </dl>

                <dl className="flex min-w-0 flex-col gap-3 rounded-xl border bg-background p-4">
                  <DetailRow label="Status">
                    <EmailStatusBadge status={detail.status} />
                  </DetailRow>
                  <DetailRow label="Attempts" mono>
                    {detail.attemptCount} / {detail.maxAttempts}
                  </DetailRow>
                  <DetailRow label="Created" mono>
                    {longDateTime(detail.createdAt)}
                  </DetailRow>
                  <DetailRow label="Last attempt" mono>
                    {detail.lastAttemptAt ? longDateTime(detail.lastAttemptAt) : '—'}
                  </DetailRow>
                  {detail.nextRetryAt && (
                    <DetailRow label="Next retry" mono>
                      {longDateTime(detail.nextRetryAt)}
                    </DetailRow>
                  )}
                  <DetailRow label="Sent at" mono>
                    {detail.sentAt ? longDateTime(detail.sentAt) : '—'}
                  </DetailRow>
                  {detail.providerMessageId && (
                    <DetailRow label="Message ID" mono>
                      {detail.providerMessageId}
                    </DetailRow>
                  )}
                  {detail.lastErrorCode && (
                    <DetailRow label="Error code" mono>
                      {detail.lastErrorCode}
                    </DetailRow>
                  )}
                  {detail.lastErrorMessage && (
                    <DetailRow label="Error message">{detail.lastErrorMessage}</DetailRow>
                  )}
                </dl>
              </div>

              {detail.attachments.length > 0 && (
                <div className="flex flex-col gap-2">
                  <p className="text-xs font-semibold tracking-[0.04em] text-muted-foreground uppercase">
                    Attachments ({detail.attachments.length})
                  </p>
                  <ul className="divide-y rounded-xl border bg-background">
                    {detail.attachments.map((att) => (
                      <li key={att.id} className="flex items-center justify-between gap-3 px-4 py-2.5 text-[13px]">
                        <div className="flex min-w-0 items-center gap-2">
                          <Paperclip className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                          <span className="truncate font-medium">{att.fileName}</span>
                          <span className="text-xs text-muted-foreground">{att.contentType}</span>
                        </div>
                        <span className="shrink-0 font-mono text-xs text-muted-foreground">
                          {formatBytes(att.sizeBytes)}
                        </span>
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              <div className="flex flex-col gap-2">
                <div className="flex items-center justify-between gap-3">
                  <p className="text-xs font-semibold tracking-[0.04em] text-muted-foreground uppercase">
                    Message body
                  </p>
                  {!detail.isBodyRedacted && detail.textBody && detail.htmlBody && (
                    <div className="inline-flex rounded-lg border bg-background p-0.5">
                      <button
                        type="button"
                        onClick={() => setBodyMode('text')}
                        className={`rounded-md px-2.5 py-1 text-xs font-medium ${
                          bodyMode === 'text' ? 'bg-secondary text-foreground' : 'text-muted-foreground'
                        }`}
                      >
                        Plain text
                      </button>
                      <button
                        type="button"
                        onClick={() => setBodyMode('html')}
                        className={`rounded-md px-2.5 py-1 text-xs font-medium ${
                          bodyMode === 'html' ? 'bg-secondary text-foreground' : 'text-muted-foreground'
                        }`}
                      >
                        HTML source
                      </button>
                    </div>
                  )}
                </div>

                {detail.isBodyRedacted ? (
                  <InfoNote className="rounded-xl border bg-background px-4 py-3">
                    This message body has been redacted and is not stored in the delivery log.
                  </InfoNote>
                ) : (
                  <pre className="max-h-60 overflow-auto rounded-xl border bg-background p-4 font-mono text-xs leading-5 whitespace-pre-wrap break-words">
                    {bodyMode === 'html' && detail.htmlBody
                      ? detail.htmlBody
                      : (detail.textBody ?? detail.htmlBody ?? 'No body content recorded.')}
                  </pre>
                )}
              </div>
            </>
          )}
        </div>

        <DialogFooter>
          {detail && canCancelEmail(detail.status) && (
            <Button type="button" variant="destructive" disabled={pending} onClick={handleCancel}>
              {cancelAction.pending ? 'Cancelling…' : 'Cancel email'}
            </Button>
          )}
          {detail && canRetryEmail(detail.status) && (
            <Button type="button" disabled={pending} onClick={handleRetry}>
              {retryAction.pending ? 'Retrying…' : 'Retry delivery'}
            </Button>
          )}
          <Button type="button" variant="outline" disabled={pending} onClick={onClose}>
            Close
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
