import { useState } from 'react'
import { CircleCheck } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { useAction } from '@/hooks/useAction'
import { markTripCompleted } from '../services/tripsApi'
import type { TripDetail } from '../types'

type MarkCompletedDialogProps = {
  trip: TripDetail
  open: boolean
  onClose: () => void
  onCompleted: (trip: TripDetail) => void
}

const km = (value: number) => `${value.toLocaleString('en-US')} km`

/**
 * Mark completed (KAN-294): the coordinator closes the trip for the driver after the proof of delivery, e.g. when the
 * driver's phone died. Asks for the ending odometer (above the start) and a reason; the driver is told.
 */
export function MarkCompletedDialog({ trip, open, onClose, onCompleted }: MarkCompletedDialogProps) {
  const [reading, setReading] = useState('')
  const [reason, setReason] = useState('')
  const { run, pending, error } = useAction(markTripCompleted)

  const startKm = trip.odometer.startKm
  const endKm = /^\d+$/.test(reading.trim()) ? Number(reading.trim()) : null
  const tooLow = endKm !== null && startKm !== null && endKm <= startKm
  const canSubmit = endKm !== null && endKm > 0 && !tooLow && reason.trim() !== '' && !pending
  const driver = trip.driver?.name ?? 'The driver'

  async function confirm() {
    if (endKm === null) return
    const updated = await run(trip.tripId, endKm, reason)
    if (updated) onCompleted(updated)
  }

  return (
    <Dialog open={open} onOpenChange={(next) => !next && !pending && onClose()}>
      <DialogContent>
        <div className="flex gap-3.5 px-6 pt-6 pb-2">
          <span className="flex size-10 shrink-0 items-center justify-center rounded-full bg-success-soft text-success">
            <CircleCheck className="size-[18px]" aria-hidden />
          </span>
          <div className="flex min-w-0 flex-col gap-1">
            <DialogTitle>Mark trip {trip.tripId} completed?</DialogTitle>
            <DialogDescription>
              {driver} sent the proof of delivery but hasn’t completed the trip. Enter the vehicle’s ending odometer to
              close it for them. {driver} gets a notification, and order {trip.orderId} becomes Completed. This can’t be
              undone.
            </DialogDescription>
          </div>
        </div>
        <div className="flex flex-col gap-4 px-6 pt-4 pb-5">
          <div className="flex flex-col gap-2">
            <label htmlFor="end-odometer" className="text-[13px] font-medium">
              Ending odometer (km) <span className="text-danger">*</span>
            </label>
            <Input
              id="end-odometer"
              inputMode="numeric"
              value={reading}
              onChange={(event) => setReading(event.target.value)}
              placeholder={startKm !== null ? `More than ${startKm}` : 'e.g. 64248'}
              aria-invalid={tooLow || undefined}
              className="font-mono"
              required
              autoFocus
            />
            <p className={tooLow ? 'text-xs text-danger' : 'text-xs text-muted-foreground'}>
              {startKm === null
                ? 'The reading on the vehicle’s dashboard now.'
                : tooLow
                  ? `Must be more than the starting reading, ${km(startKm)}.`
                  : endKm !== null
                    ? `Started at ${km(startKm)} · ${km(endKm - startKm)} driven`
                    : `Started at ${km(startKm)}`}
            </p>
          </div>
          <div className="flex flex-col gap-2">
            <label htmlFor="complete-reason" className="text-[13px] font-medium">
              Why couldn’t the driver complete it? <span className="text-danger">*</span>
            </label>
            <Textarea
              id="complete-reason"
              value={reason}
              onChange={(event) => setReason(event.target.value)}
              placeholder="e.g. The driver’s phone died after the delivery and they called in the reading. The driver sees this."
              className="h-[96px]"
              required
            />
          </div>
          {error && <Banner tone="danger" title="Couldn’t complete the trip" message={error.message} />}
        </div>
        <DialogFooter>
          <Button type="button" variant="ghost" className="text-brand hover:text-brand" onClick={onClose} disabled={pending}>
            Keep in progress
          </Button>
          <Button type="button" onClick={confirm} disabled={!canSubmit}>
            {pending ? 'Completing…' : 'Mark completed'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
