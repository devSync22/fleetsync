import { useState, type FormEvent, type ReactNode } from 'react'
import { Truck } from 'lucide-react'
import { Link } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { InfoNote } from '@/components/shared/InfoNote'
import { KeyValueRow } from '@/components/shared/KeyValueRow'
import { OptionCard } from '@/components/shared/OptionCard'
import { StatusBadge } from '@/components/shared/StatusBadge'
import { TextField } from '@/components/shared/TextField'
import { Button } from '@/components/ui/button'
import type { ApiError } from '@/services/apiClient'
import { manualStatuses, vehicleTypeLabel } from '../vehicleLabels'
import type { Vehicle, VehicleInput, VehicleStatus, VehicleType } from '../types'
import { VehicleTypePicker } from './VehicleTypePicker'

type Form = {
  plate: string
  make: string
  model: string
  year: string
  chassisNo: string
  type: VehicleType
  capacity: string
  homeBase: string
  odometer: string
  status: VehicleStatus
}

type Errors = Partial<Record<keyof Form, string>>

const THIS_YEAR = new Date().getFullYear()
/** "48,210" → 48210 */
const toNumber = (value: string) => Number(value.replace(/[,\s]/g, ''))

/**
 * Client-side checks; the API validates again. <paramref name="minOdometer"/> is the current reading when editing:
 * the odometer never goes down.
 */
function validate(form: Form, editing: boolean, minOdometer: number): Errors {
  const errors: Errors = {}
  // Sri Lankan plates: province letters, then letters and digits, e.g. "WP CAB-4521", "CP NA-3390".
  if (!editing && !/^[A-Z]{2}\s?[A-Z]{1,3}[-\s]?\d{4}$/i.test(form.plate.trim())) errors.plate = 'Enter a plate like WP CAB-4521'
  if (!form.model.trim()) errors.model = 'Enter the model'
  if (form.year.trim()) {
    const year = toNumber(form.year)
    if (!Number.isInteger(year) || year < 1980 || year > THIS_YEAR + 1) errors.year = `Enter a year between 1980 and ${THIS_YEAR + 1}`
  }
  const capacity = toNumber(form.capacity)
  if (!(capacity > 0) || capacity > 100) errors.capacity = 'Enter the load capacity in tonnes'
  if (!form.homeBase.trim()) errors.homeBase = 'Enter where the vehicle is kept'
  const odometer = toNumber(form.odometer)
  if (!Number.isInteger(odometer) || odometer < 0) errors.odometer = 'Enter the odometer reading in whole km'
  else if (odometer < minOdometer) errors.odometer = `The odometer can’t go down: it is at ${minOdometer.toLocaleString('en-LK')} km`
  return errors
}

function FormSection({ title, subtitle, children }: { title: string; subtitle?: string; children: ReactNode }) {
  return (
    <section className="rounded-xl border bg-card">
      <header className="flex flex-col gap-0.5 border-b px-6 py-4">
        <h2 className="text-base leading-6 font-semibold">{title}</h2>
        {subtitle && <p className="text-xs text-muted-foreground">{subtitle}</p>}
      </header>
      <div className="px-6 py-5">{children}</div>
    </section>
  )
}

type VehicleFormProps = {
  /** The vehicle being edited; omitted when adding. */
  vehicle?: Vehicle
  pending: boolean
  error: ApiError | null
  onSubmit: (input: VehicleInput) => void
}

/**
 * The Add vehicle form (378:7357), also used to edit a vehicle. The summary card on the right previews the vehicle as
 * it will appear in the list. Capacity is in tonnes (the Fleet module's unit); the plate can't change once added.
 */
export function VehicleForm({ vehicle, pending, error, onSubmit }: VehicleFormProps) {
  const editing = !!vehicle
  const minOdometer = vehicle?.odometerKm ?? 0
  const [submitted, setSubmitted] = useState(false)
  const [form, setForm] = useState<Form>(() => ({
    plate: vehicle?.plate ?? '',
    make: vehicle?.make ?? '',
    model: vehicle?.model ?? '',
    year: vehicle?.year ? String(vehicle.year) : '',
    chassisNo: vehicle?.chassisNo ?? '',
    type: vehicle?.type ?? 'light-5',
    capacity: vehicle ? String(vehicle.capacityTonnes) : '',
    homeBase: vehicle?.homeBase ?? '',
    odometer: vehicle ? vehicle.odometerKm.toLocaleString('en-LK') : '',
    status: vehicle?.status ?? 'available',
  }))
  const errors = submitted ? validate(form, editing, minOdometer) : {}

  function set<K extends keyof Form>(key: K, value: Form[K]) {
    setForm((current) => ({ ...current, [key]: value }))
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    setSubmitted(true)
    if (Object.keys(validate(form, editing, minOdometer)).length > 0) return
    onSubmit({
      plate: form.plate,
      make: form.make,
      model: form.model,
      year: form.year.trim() ? toNumber(form.year) : null,
      chassisNo: form.chassisNo,
      type: form.type,
      capacityTonnes: toNumber(form.capacity),
      homeBase: form.homeBase,
      odometerKm: toNumber(form.odometer),
      status: form.status,
    })
  }

  const odometer = toNumber(form.odometer)

  return (
    <form onSubmit={submit} noValidate className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
      <div className="flex min-w-0 flex-col gap-6">
        <FormSection title="Vehicle details">
          <div className="grid gap-4 md:grid-cols-2">
            <TextField
              label="Registration number"
              monospace
              value={form.plate}
              onChange={(e) => set('plate', e.target.value.toUpperCase())}
              placeholder="WP CAB-9145"
              readOnly={editing}
              invalid={!!errors.plate}
              helperText={errors.plate ?? (editing ? 'The registration number can’t be changed' : 'As on the number plate · must be unique')}
            />
            <VehicleTypePicker value={form.type} onChange={(type) => set('type', type)} />
            <TextField label="Make" value={form.make} onChange={(e) => set('make', e.target.value)} placeholder="Isuzu" helperText="Optional" />
            <TextField
              label="Model"
              value={form.model}
              onChange={(e) => set('model', e.target.value)}
              placeholder="NPR 75"
              invalid={!!errors.model}
              helperText={errors.model}
            />
            <TextField
              label="Year"
              inputMode="numeric"
              monospace
              value={form.year}
              onChange={(e) => set('year', e.target.value)}
              placeholder={String(THIS_YEAR)}
              invalid={!!errors.year}
              helperText={errors.year ?? 'Optional'}
            />
            <TextField
              label="Chassis number"
              monospace
              value={form.chassisNo}
              onChange={(e) => set('chassisNo', e.target.value.toUpperCase())}
              placeholder="JALNPR85OK7100123"
              helperText="Optional · must be unique"
            />
          </div>
        </FormSection>

        <FormSection title="Capacity and odometer" subtitle="Used to match vehicles to orders and to schedule services">
          <div className="grid gap-4 md:grid-cols-2">
            <TextField
              label="Capacity (tonnes)"
              inputMode="decimal"
              monospace
              value={form.capacity}
              onChange={(e) => set('capacity', e.target.value)}
              placeholder="4.5"
              invalid={!!errors.capacity}
              helperText={errors.capacity}
            />
            <TextField
              label="Home base"
              value={form.homeBase}
              onChange={(e) => set('homeBase', e.target.value)}
              placeholder="Colombo depot"
              invalid={!!errors.homeBase}
              helperText={errors.homeBase ?? 'Where the vehicle is kept between trips'}
            />
            <TextField
              className="md:col-span-2"
              label="Current odometer (km)"
              inputMode="numeric"
              monospace
              value={form.odometer}
              onChange={(e) => set('odometer', e.target.value)}
              placeholder="48,210"
              invalid={!!errors.odometer}
              helperText={
                errors.odometer ?? (editing ? 'Only goes up: a higher value is saved as a new reading.' : 'Read from the dashboard.')
              }
            />
          </div>
        </FormSection>

        <FormSection title="Operating status" subtitle="Can coordinators assign this vehicle to trips?">
          <fieldset className="grid gap-3 md:grid-cols-2">
            <legend className="sr-only">Operating status</legend>
            {manualStatuses.map((status) => (
              <OptionCard
                key={status.id}
                name="vehicle-status"
                value={status.id}
                checked={form.status === status.id}
                onSelect={(value) => set('status', value as VehicleStatus)}
                title={status.label}
                description={status.hint}
              />
            ))}
          </fieldset>
          {form.status === 'retired' && vehicle?.status !== 'retired' ? (
            <Banner
              className="mt-4"
              tone="danger"
              title="Retiring is final"
              message="A retired vehicle can’t be edited or brought back. Its past trips keep showing it."
            />
          ) : (
            <InfoNote className="mt-4">
              Trips already assigned to this vehicle keep it; the coordinator sees the new status on the Availability page.
            </InfoNote>
          )}
        </FormSection>

        {error && <Banner tone="danger" title={editing ? 'Couldn’t save the vehicle' : 'Couldn’t add the vehicle'} message={error.message} />}

        <div className="flex gap-2">
          <Button asChild variant="outline">
            <Link to="/admin/vehicles">Cancel</Link>
          </Button>
          <Button type="submit" disabled={pending}>
            {pending ? 'Saving…' : editing ? 'Save changes' : 'Add vehicle'}
          </Button>
        </div>
      </div>

      <div className="flex min-w-0 flex-col gap-6">
        <FormSection title="Summary">
          <div className="flex items-center gap-3 border-b pb-4">
            <span className="flex size-10 items-center justify-center rounded-lg bg-secondary text-muted-foreground">
              <Truck className="size-5" aria-hidden />
            </span>
            <div className="flex min-w-0 flex-col">
              <span className="truncate font-mono text-base font-medium">{form.plate || 'New vehicle'}</span>
              <span className="truncate text-xs text-muted-foreground">
                {[[form.make, form.model].filter(Boolean).join(' '), form.year].filter(Boolean).join(' · ') || 'Model and year'}
              </span>
            </div>
          </div>
          <dl className="flex flex-col gap-3 pt-4">
            <KeyValueRow label="Type">{vehicleTypeLabel(form.type)}</KeyValueRow>
            <KeyValueRow label="Capacity" mono>
              {form.capacity ? `${form.capacity} t` : '—'}
            </KeyValueRow>
            <KeyValueRow label="Odometer" mono>
              {form.odometer && Number.isFinite(odometer) ? `${odometer.toLocaleString('en-LK')} km` : '—'}
            </KeyValueRow>
            <KeyValueRow label="Home base">{form.homeBase || '—'}</KeyValueRow>
            <KeyValueRow label="Status">
              <StatusBadge status={form.status} />
            </KeyValueRow>
          </dl>
        </FormSection>

        {!editing && (
          <FormSection title="What happens next">
            <ol className="flex flex-col gap-3 text-[13px] leading-5">
              {[
                'The vehicle appears in the Vehicles list and in Availability.',
                'Coordinators can assign it to trips with a driver and mechanic.',
                'The odometer reading is saved as its first reading; later readings come from trips.',
              ].map((step, i) => (
                <li key={step} className="flex gap-3">
                  <span className="flex size-5 shrink-0 items-center justify-center rounded-full bg-secondary text-[11px] font-semibold text-muted-foreground">
                    {i + 1}
                  </span>
                  {step}
                </li>
              ))}
            </ol>
          </FormSection>
        )}
      </div>
    </form>
  )
}
