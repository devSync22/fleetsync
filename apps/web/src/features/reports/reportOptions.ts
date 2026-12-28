import { localDay } from '@/lib/localTime'
import type { FilterOption, ReportType } from './types'

export const reportTypes: { id: ReportType; label: string; description: string }[] = [
  { id: 'trip-summary', label: 'Trip summary', description: 'Trips completed and cancelled, distance and revenue' },
  { id: 'vehicle-utilisation', label: 'Vehicle utilisation', description: 'Days on trips, idle days and vehicles in maintenance' },
  { id: 'driver-activity', label: 'Driver activity', description: 'Trips, distance and late starts per driver' },
  { id: 'orders-payments', label: 'Orders and payments', description: 'Orders, quotations and payment status' },
]

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

const pad = (n: number) => String(n).padStart(2, '0')
const iso = (year: number, month: number, day: number) => `${year}-${pad(month)}-${pad(day)}`
/** Days in a month (month 1–12). */
const daysIn = (year: number, month: number) => new Date(Date.UTC(year, month, 0)).getUTCDate()

/** A period id is "from_to" (Sri Lankan days, both included). */
export function periodRange(id: string): { from: string; to: string } {
  const [from, to] = id.split('_')
  return { from, to }
}

/**
 * The Period choices, worked out from today in Sri Lanka: this month to date, the two months before, this quarter to
 * date and last quarter ("1 – 17 Dec 2026", "Nov 2026", "Oct 2026", "Q4 2026 to date", "Q3 2026").
 */
export function buildPeriods(now = new Date()): FilterOption[] {
  const [year, month, day] = localDay(now).split('-').map(Number)
  const options: FilterOption[] = [
    { id: `${iso(year, month, 1)}_${iso(year, month, day)}`, label: `This month · ${day === 1 ? '' : '1 – '}${day} ${MONTHS[month - 1]} ${year}` },
  ]

  for (const back of [1, 2]) {
    const m = ((month - 1 - back + 12) % 12) + 1
    const y = month - back < 1 ? year - 1 : year
    options.push({ id: `${iso(y, m, 1)}_${iso(y, m, daysIn(y, m))}`, label: `${MONTHS[m - 1]} ${y}` })
  }

  const quarter = Math.floor((month - 1) / 3) + 1
  const quarterStart = (quarter - 1) * 3 + 1
  options.push({ id: `${iso(year, quarterStart, 1)}_${iso(year, month, day)}`, label: `Q${quarter} ${year} to date` })

  const lastQuarter = quarter === 1 ? 4 : quarter - 1
  const lastQuarterYear = quarter === 1 ? year - 1 : year
  const lastStart = (lastQuarter - 1) * 3 + 1
  options.push({
    id: `${iso(lastQuarterYear, lastStart, 1)}_${iso(lastQuarterYear, lastStart + 2, daysIn(lastQuarterYear, lastStart + 2))}`,
    label: `Q${lastQuarter} ${lastQuarterYear}`,
  })

  return options
}

export const ALL = 'all'

export const reportTypeLabel = (id: ReportType) => reportTypes.find((t) => t.id === id)?.label ?? id
