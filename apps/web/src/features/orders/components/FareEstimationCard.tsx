import { useState } from 'react'
import { useNavigate } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { InfoNote } from '@/components/shared/InfoNote'
import { SectionCard } from '@/components/shared/SectionCard'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { formatLKR } from '@/lib/utils'
import type { ApiError } from '@/services/apiClient'
import { distanceLine, totalOf, vehicleClasses } from '../fareRates'
import { useFareRates } from '../hooks/useFareRates'
import { saveQuotationDraft, sendQuotation } from '../services/ordersApi'
import type { FareLine, OrderDetail, VehicleClass } from '../types'

const amountFormatter = new Intl.NumberFormat('en-LK')

const fieldClass =
  'rounded-lg border border-line bg-card px-3 py-2.5 text-[13px] outline-none placeholder:text-faint focus-visible:border-brand focus-visible:ring-3 focus-visible:ring-ring/15'

function AmountInput({ line, onChange }: { line: FareLine; onChange: (amount: number) => void }) {
  return (
    <label className="flex w-[120px] shrink-0 items-center justify-end gap-1.5 rounded-md border border-line px-2.5 py-1.5 focus-within:ring-3 focus-within:ring-ring/50">
      <span className="text-xs text-muted-foreground">LKR</span>
      <input
        inputMode="numeric"
        aria-label={`${line.label} amount in LKR`}
        value={amountFormatter.format(line.amount)}
        onChange={(event) => onChange(Number(event.target.value.replace(/\D/g, '')) || 0)}
        className="w-full min-w-0 bg-transparent text-right font-mono text-[13px] font-medium outline-none"
      />
    </label>
  )
}

/** The API's field messages ("Enter the distance in km.") when it rejected the form, else its general message. */
function errorText(error: ApiError) {
  const fields = Object.values(error.fieldErrors).flat()
  return fields.length > 0 ? fields.join(' ') : error.message
}

/**
 * "Fare estimation": distance, price lines, total, validity and message, then Save draft / Send quotation.
 * The distance charge is km × the vehicle type's rate from the API; the API calculates it again when sending.
 */
export function FareEstimationCard({ order }: { order: OrderDetail }) {
  const navigate = useNavigate()
  const rates = useFareRates()
  const [vehicleClass, setVehicleClass] = useState<VehicleClass>(order.estimate.vehicleClass)
  const [distanceKm, setDistanceKm] = useState<number | null>(order.estimate.distanceKm)
  const [lines, setLines] = useState<FareLine[]>(order.estimate.lines)
  const [validUntil, setValidUntil] = useState(order.estimate.validUntil)
  const [message, setMessage] = useState(order.estimate.message)
  const [savedAt, setSavedAt] = useState<string | null>(order.estimate.savedAt)
  const save = useAction(saveQuotationDraft)
  const send = useAction(sendQuotation)

  const ratePerKm = rates.state.status === 'success' ? rates.state.data.find((r) => r.vehicleClass === vehicleClass)?.ratePerKm : undefined
  const distance = distanceKm && ratePerKm !== undefined ? distanceLine(distanceKm, ratePerKm) : null
  const total = (distance?.amount ?? 0) + totalOf(lines)
  const input = { vehicleClass, distanceKm, lines, validUntil, message }

  function changeAmount(id: string, amount: number) {
    setLines((current) => current.map((line) => (line.id === id ? { ...line, amount } : line)))
  }

  async function saveDraft() {
    const result = await save.run(order.orderId, input)
    if (result) setSavedAt(result.savedAt)
  }

  async function sendIt() {
    const result = await send.run(order.orderId, input)
    if (result) navigate(`/coordinator/orders/${order.orderId}/quotation-sent`, { state: { justSent: true } })
  }

  const error = send.error ?? save.error
  const busy = save.pending || send.pending
  const canSend = !busy && distance !== null && total > 0 && validUntil !== ''

  return (
    <SectionCard title="Fare estimation" subtitle="Sent to the customer as a quotation by email">
      <div className="flex flex-col gap-3.5 px-5 py-[18px]">
        <div className="grid grid-cols-[minmax(0,1fr)_120px] gap-3">
          <div className="flex flex-col gap-1.5">
            <span className="text-[13px] font-medium">Vehicle type needed</span>
            <FilterSelect
              label="Vehicle type needed"
              value={vehicleClass}
              onChange={setVehicleClass}
              className="w-full"
              options={vehicleClasses.map((v) => ({ id: v.id, label: v.label }))}
            />
          </div>
          <label className="flex flex-col gap-1.5">
            <span className="text-[13px] font-medium">Distance (km)</span>
            <input
              type="number"
              inputMode="numeric"
              min={1}
              max={2000}
              value={distanceKm ?? ''}
              onChange={(event) => setDistanceKm(event.target.value === '' ? null : Math.max(0, Math.round(Number(event.target.value))))}
              className={`${fieldClass} font-mono`}
            />
          </label>
        </div>

        {rates.state.status === 'error' && (
          <Banner tone="danger" title="Couldn’t load the fare rates" message="The distance charge can’t be priced until they load." />
        )}

        <div className="overflow-hidden rounded-[10px] border">
          <div className="flex items-center gap-3 border-b bg-background/60 px-3.5 py-2.5">
            <div className="flex min-w-0 flex-1 flex-col gap-px">
              <p className="text-[13px] font-medium">Distance charge</p>
              <p className="text-xs text-muted-foreground">{distance?.detail ?? 'Enter the distance to price it'}</p>
            </div>
            <p className="w-[120px] shrink-0 pr-2.5 text-right font-mono text-[13px] font-medium">
              {distance ? formatLKR(distance.amount) : '—'}
            </p>
          </div>
          {lines.map((line) => (
            <div key={line.id} className="flex items-center gap-3 border-b px-3.5 py-2.5">
              <div className="flex min-w-0 flex-1 flex-col gap-px">
                <p className="text-[13px] font-medium">{line.label}</p>
                {line.detail && <p className="text-xs text-muted-foreground">{line.detail}</p>}
              </div>
              <AmountInput line={line} onChange={(amount) => changeAmount(line.id, amount)} />
            </div>
          ))}
          <div className="flex items-center bg-background px-3.5 py-3">
            <p className="flex-1 text-sm font-semibold">Total quotation</p>
            <p className="font-mono text-base font-medium">{formatLKR(total)}</p>
          </div>
        </div>

        <label className="flex flex-col gap-1.5">
          <span className="text-[13px] leading-5 font-medium">Valid until</span>
          <input
            type="datetime-local"
            value={validUntil}
            onChange={(event) => setValidUntil(event.target.value)}
            required
            className={`${fieldClass} text-sm`}
          />
          <span className="text-xs text-muted-foreground">The quotation expires after this date and time (at most 30 days ahead).</span>
        </label>

        <label className="flex flex-col gap-1.5">
          <span className="text-[13px] font-medium">Message to customer (optional)</span>
          <input
            value={message}
            onChange={(event) => setMessage(event.target.value)}
            placeholder="Anything the customer should know about this price"
            className={fieldClass}
          />
        </label>

        {error && <Banner tone="danger" title="Couldn’t save the quotation" message={errorText(error)} />}

        <div className="flex items-center justify-end gap-2">
          {savedAt && !busy && <span className="mr-auto text-xs text-muted-foreground">Draft saved at {savedAt}</span>}
          <Button type="button" variant="outline" onClick={saveDraft} disabled={busy}>
            {save.pending ? 'Saving…' : 'Save draft'}
          </Button>
          <Button type="button" onClick={sendIt} disabled={!canSend}>
            {send.pending ? 'Sending…' : 'Send quotation'}
          </Button>
        </div>
        <InfoNote>Lines left at LKR 0 are not sent. The customer can accept or decline from their account.</InfoNote>
      </div>
    </SectionCard>
  )
}
