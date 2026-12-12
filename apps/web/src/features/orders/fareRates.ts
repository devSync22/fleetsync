import type { FareLine, VehicleClass } from './types'

/** Vehicle classes offered in "Vehicle type needed". Their per-km rates come from the API (GET /orders/fare-rates). */
export const vehicleClasses: { id: VehicleClass; label: string }[] = [
  { id: 'light-5', label: 'Light truck · up to 5 t' },
  { id: 'heavy-9', label: 'Heavy truck · up to 9 t' },
  { id: 'heavy-14', label: 'Heavy truck · up to 14 t' },
]

export function vehicleClassOf(id: VehicleClass) {
  return vehicleClasses.find((v) => v.id === id) ?? vehicleClasses[1]
}

const rateFormatter = new Intl.NumberFormat('en-LK', { maximumFractionDigits: 2 })

/**
 * The distance line as the coordinator sees it: "km × rate". Only a preview — the API calculates the real one
 * when the quotation is sent, so the two always agree as long as the rates come from the API.
 */
export function distanceLine(distanceKm: number, ratePerKm: number): FareLine {
  return {
    id: 'distance',
    kind: 'distance',
    label: 'Distance charge',
    detail: `${distanceKm} km × LKR ${rateFormatter.format(ratePerKm)}`,
    amount: distanceKm * ratePerKm,
  }
}

export function totalOf(lines: FareLine[]) {
  return lines.reduce((sum, line) => sum + (Number.isFinite(line.amount) ? line.amount : 0), 0)
}
