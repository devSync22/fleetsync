import { useCallback, useState } from 'react'
import { File, X } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { InfoNote } from '@/components/shared/InfoNote'
import { TextField } from '@/components/shared/TextField'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogTitle } from '@/components/ui/dialog'
import { useAction } from '@/hooks/useAction'
import { useAsyncData } from '@/hooks/useAsyncData'
import { categoryLabels } from '../labels'
import { countForExport, exportAuditLog, exportFileName } from '../services/auditLogApi'
import type { ExportRequest } from '../types'

/** yyyy-mm-dd in local time. */
const isoDay = (date: Date) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`

type ExportAuditDialogProps = {
  /** Filters set on the page; the export uses the same ones. */
  filters: ExportRequest['filters']
  /** The selected user's name, for the filter chip (the filter itself holds their id). */
  userName: string | null
  onClose: () => void
  onExported: (count: number) => void
}

/**
 * "Audit log / Export" (106:2706): date range and what to include, downloaded as CSV.
 * The frame also offers PDF and Excel; those need a server-side export the API doesn't have yet,
 * so only CSV is offered. "Include change details" is gone too: the API records no before/after values.
 */
export function ExportAuditDialog({ filters, userName, onClose, onExported }: ExportAuditDialogProps) {
  const today = new Date()
  const [from, setFrom] = useState(() => isoDay(new Date(today.getFullYear(), today.getMonth(), 1)))
  const [to, setTo] = useState(() => isoDay(today))
  const [includeIpAddress, setIncludeIpAddress] = useState(false)
  const { run, pending, error } = useAction(exportAuditLog)
  const validRange = !!from && !!to && from <= to

  // How many events the export will hold; asked again whenever the range changes.
  const loadCount = useCallback(
    () => (validRange ? countForExport({ from, to, filters }) : Promise.resolve(null)),
    // filters is a fresh object each render, so depend on its values.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [from, to, validRange, filters.user, filters.module, filters.result],
  )
  const count = useAsyncData(loadCount)

  const chips = [
    filters.user === 'all' ? 'All users' : (userName ?? 'One user'),
    filters.module === 'all' ? 'All modules' : categoryLabels[filters.module],
    filters.result === 'all' ? 'All results' : filters.result === 'success' ? 'Success only' : 'Failed only',
  ]
  const countLabel = !validRange
    ? 'Pick a valid date range'
    : count.state.status === 'success' && count.state.data !== null
      ? `${count.state.data.toLocaleString('en-LK')} events`
      : count.state.status === 'error'
        ? 'Couldn’t count the events'
        : 'Counting events…'

  async function submit() {
    const result = await run({ from, to, includeIpAddress, filters })
    if (result) onExported(result.count)
  }

  return (
    <Dialog open onOpenChange={(open) => !open && !pending && onClose()}>
      <DialogContent className="max-w-[520px]">
        <div className="flex items-start justify-between gap-4 px-6 pt-6">
          <div className="flex flex-col gap-1">
            <DialogTitle className="text-xl">Export audit report</DialogTitle>
            <DialogDescription>Download the audit log for a date range as a CSV file.</DialogDescription>
          </div>
          <DialogClose aria-label="Close" className="rounded-md p-1 text-muted-foreground hover:bg-secondary">
            <X className="size-5" aria-hidden />
          </DialogClose>
        </div>

        <div className="flex min-h-0 flex-col gap-5 overflow-y-auto px-6 py-5">
          <div className="grid gap-3 sm:grid-cols-2">
            <TextField label="From" type="date" value={from} max={to} onChange={(e) => setFrom(e.target.value)} />
            <TextField label="To" type="date" value={to} min={from} max={isoDay(today)} onChange={(e) => setTo(e.target.value)} />
          </div>

          <div className="flex flex-col gap-2">
            <p className="text-[13px] font-medium">Filters applied</p>
            <div className="flex flex-wrap gap-2">
              {chips.map((chip) => (
                <span key={chip} className="rounded-md bg-secondary px-2.5 py-1 text-xs text-muted-foreground">
                  {chip}
                </span>
              ))}
            </div>
            <p className="text-xs text-muted-foreground">Uses the filters currently set on the audit log.</p>
          </div>

          <label className="flex items-start gap-2.5">
            <Checkbox className="mt-0.5" checked={includeIpAddress} onCheckedChange={(c) => setIncludeIpAddress(c === true)} />
            <span className="flex flex-col">
              <span className="text-[13px] font-medium">Include IP address</span>
              <span className="text-xs text-muted-foreground">Only if needed for an investigation</span>
            </span>
          </label>

          <div className="flex items-center gap-3 rounded-[10px] bg-secondary px-4 py-3">
            <File className="size-5 shrink-0 text-muted-foreground" aria-hidden />
            <div className="flex min-w-0 flex-col">
              <span className="text-[13px] font-semibold">{countLabel}</span>
              <span className="truncate font-mono text-xs text-muted-foreground">{exportFileName({ from, to })}</span>
            </div>
          </div>

          <InfoNote>The file holds personal data (names, emails). Store it securely.</InfoNote>
          {error && <Banner tone="danger" title="Couldn’t export" message={error.message} />}
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" onClick={onClose} disabled={pending}>
            Cancel
          </Button>
          <Button type="button" onClick={submit} disabled={pending || !validRange}>
            {pending ? 'Exporting…' : 'Export CSV'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
