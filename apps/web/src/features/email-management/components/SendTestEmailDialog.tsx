import { useState, type FormEvent } from 'react'
import { Send, X } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { TextField } from '@/components/shared/TextField'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogTitle,
} from '@/components/ui/dialog'
import { Textarea } from '@/components/ui/textarea'
import { useAction } from '@/hooks/useAction'
import { sendTestEmail } from '../services/emailApi'
import type { EmailSendResult } from '../types'

type SendTestEmailDialogProps = {
  open: boolean
  onClose: () => void
  onSent: (result: EmailSendResult, recipient: string) => void
}

export function SendTestEmailDialog({ open, onClose, onSent }: SendTestEmailDialogProps) {
  const [to, setTo] = useState('')
  const [subject, setSubject] = useState('')
  const [body, setBody] = useState('')
  const { run, pending, error } = useAction(sendTestEmail)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const recipient = to.trim()
    if (!recipient) return

    const result = await run({
      to: recipient,
      subject: subject.trim() || undefined,
      body: body.trim() || undefined,
    })
    if (result) {
      onSent(result, recipient)
    }
  }

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent className="max-w-[540px]" onOpenAutoFocus={(event) => event.preventDefault()}>
        <form onSubmit={handleSubmit}>
          <div className="flex items-start gap-3 border-b px-6 pt-5 pb-4">
            <span className="flex size-10 shrink-0 items-center justify-center rounded-full bg-brand-soft text-brand">
              <Send className="size-[18px]" aria-hidden />
            </span>
            <div className="flex min-w-0 flex-1 flex-col gap-1">
              <DialogTitle className="text-lg leading-6">Send test email</DialogTitle>
              <DialogDescription>
                Queue a diagnostic email through the active transport and monitor its delivery log.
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

          <div className="flex flex-col gap-4 px-6 py-5">
            <TextField
              label="Recipient email"
              type="email"
              name="to"
              required
              autoFocus
              placeholder="admin@fleetsync.lk"
              value={to}
              invalid={Boolean(error?.fieldError('to'))}
              helperText={error?.fieldError('to')}
              onChange={(event) => setTo(event.target.value)}
            />

            <TextField
              label="Subject (optional)"
              type="text"
              name="subject"
              maxLength={255}
              placeholder="Leave blank for default FleetSync test subject"
              value={subject}
              invalid={Boolean(error?.fieldError('subject'))}
              helperText={error?.fieldError('subject')}
              onChange={(event) => setSubject(event.target.value)}
            />

            <div className="flex flex-col gap-1.5">
              <label htmlFor="test-email-body" className="text-[13px] font-medium">
                Body (optional)
              </label>
              <Textarea
                id="test-email-body"
                name="body"
                rows={4}
                maxLength={10000}
                placeholder="Leave blank for default diagnostic message"
                value={body}
                onChange={(event) => setBody(event.target.value)}
              />
              {error?.fieldError('body') && (
                <p className="text-xs text-danger">{error.fieldError('body')}</p>
              )}
            </div>

            {error && <Banner tone="danger" title={error.title} message={error.detail} />}
          </div>

          <DialogFooter>
            <Button type="button" variant="outline" disabled={pending} onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" disabled={!to.trim() || pending}>
              {pending ? 'Queueing…' : 'Send test email'}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
