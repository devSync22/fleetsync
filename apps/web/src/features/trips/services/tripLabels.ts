import { localDay, shortDate, shortDateTime, timeOf } from '@/lib/localTime'

/** Labels shared by the trip services: the API sends numbers, ISO dates and enum values; screens show these. */

export type ApiCargoType = 'pallets' | 'bags' | 'cartons' | 'loose-items'
export type ApiVehicleType = 'light-5' | 'heavy-9' | 'heavy-14'
export type ApiLicenceClass = 'light' | 'light-lorry' | 'heavy' | 'heavy-trailer'

export const km = (value: number) => `${value.toLocaleString('en-LK')} km`

export function initialsOf(name: string) {
  return name
    .split(' ')
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0].toUpperCase())
    .join('')
}

/** "08:00" for today, "22 Oct 07:00" for another day: the table's Scheduled and Started columns. */
export function tableTime(iso: string): string {
  return localDay(iso) === localDay(new Date()) ? timeOf(iso) : `${shortDate(iso)} ${timeOf(iso)}`
}

/** "22 Oct, 07:00 – 12:30", or both dates when the window crosses midnight. */
export function windowLabel(start: string, end: string): string {
  return localDay(start) === localDay(end)
    ? `${shortDateTime(start)} – ${timeOf(end)}`
    : `${shortDateTime(start)} – ${shortDateTime(end)}`
}

/** 11500 kg → "11.5 t", 800 kg → "800 kg". */
export function weightLabel(kg: number): string {
  if (kg < 1000) return `${kg.toLocaleString('en-LK')} kg`
  return `${(kg / 1000).toLocaleString('en-LK', { maximumFractionDigits: 1 })} t`
}

export const cargoNouns: Record<ApiCargoType, string> = { pallets: 'pallets', bags: 'bags', cartons: 'cartons', 'loose-items': 'items' }

export const vehicleTypeLabels: Record<ApiVehicleType, string> = { 'light-5': 'Light · 5 t', 'heavy-9': 'Heavy · 9 t', 'heavy-14': 'Heavy · 14 t' }

export const licenceLabels: Record<ApiLicenceClass, string> = {
  light: 'light vehicle licence',
  'light-lorry': 'light lorry licence',
  heavy: 'heavy vehicle licence',
  'heavy-trailer': 'heavy trailer licence',
}

/** Licence groups that may drive each vehicle type (trips-availability-plan.md §5, same as the API). */
export function canDrive(licence: ApiLicenceClass, vehicleType: ApiVehicleType): boolean {
  if (vehicleType === 'light-5') return licence === 'light-lorry' || licence === 'heavy' || licence === 'heavy-trailer'
  return licence === 'heavy' || licence === 'heavy-trailer'
}
