import { fixMonth, localDay } from '@/lib/localTime'
import type { ScheduledPerson, ScheduledVehicle, TimeWindow, VehicleWindowStatus } from './types'

/** The timeline shows 06:00–20:00; bookings outside it are clipped to its edges. */
export const DAY_START = 6 * 60
export const DAY_END = 20 * 60

export const timeWindows: TimeWindow[] = [
  { id: '06-12', label: '06:00 – 12:00', start: '06:00', end: '12:00' },
  { id: '08-14', label: '08:00 – 14:00', start: '08:00', end: '14:00' },
  { id: '12-18', label: '12:00 – 18:00', start: '12:00', end: '18:00' },
  { id: '14-20', label: '14:00 – 20:00', start: '14:00', end: '20:00' },
  { id: 'day', label: 'Whole day', start: '00:00', end: '24:00' },
]

export const DEFAULT_WINDOW = timeWindows[1]

/** How many days ahead the Day picker offers, today included. */
export const SCHEDULE_DAYS = 14

const dayLabelFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'UTC',
  weekday: 'short',
  day: 'numeric',
  month: 'short',
  year: 'numeric',
})

/** Today and the next 13 days in Sri Lanka: `{ id: '2026-12-16', label: 'Wed, 16 Dec 2026' }`. */
export function scheduleDates(now = new Date()): { id: string; label: string }[] {
  const today = Date.parse(`${localDay(now)}T00:00:00Z`)
  return Array.from({ length: SCHEDULE_DAYS }, (_, i) => {
    const day = new Date(today + i * 86_400_000)
    const label = fixMonth(dayLabelFormat.format(day)).replace(/^(\w+) /, '$1, ')
    return { id: day.toISOString().slice(0, 10), label: i === 0 ? `Today, ${label.split(', ')[1]}` : label }
  })
}

export function toMinutes(time: string) {
  const [h, m] = time.split(':').map(Number)
  return h * 60 + m
}

/** Position on the 06:00–20:00 timeline, 0–100. */
export function timelinePercent(time: string) {
  const clamped = Math.min(Math.max(toMinutes(time), DAY_START), DAY_END)
  return ((clamped - DAY_START) / (DAY_END - DAY_START)) * 100
}

type Span = { start: string; end: string }

function overlaps(booking: Span, window: TimeWindow) {
  return toMinutes(booking.start) < toMinutes(window.end) && toMinutes(booking.end) > toMinutes(window.start)
}

/** Service in the window wins over trips: the vehicle is in the workshop. */
export function vehicleStatus(vehicle: ScheduledVehicle, window: TimeWindow): VehicleWindowStatus {
  const inWindow = vehicle.bookings.filter((b) => overlaps(b, window))
  if (inWindow.some((b) => b.kind === 'service')) return 'maintenance'
  return inWindow.length > 0 ? 'busy' : 'free'
}

/** The most bookings that run at the same moment inside the window. */
export function peakInWindow(bookings: Span[], window: TimeWindow): number {
  const from = toMinutes(window.start)
  const to = toMinutes(window.end)
  const edges = bookings
    .filter((b) => overlaps(b, window))
    .flatMap((b) => [
      { at: Math.max(toMinutes(b.start), from), step: 1 },
      { at: Math.min(toMinutes(b.end), to), step: -1 },
    ])
    // An end and a start at the same minute don't overlap: count the end first.
    .sort((a, b) => a.at - b.at || a.step - b.step)
  let current = 0
  let peak = 0
  for (const edge of edges) {
    current += edge.step
    peak = Math.max(peak, current)
  }
  return peak
}

/** Free for a new trip in the window: not blocked, and below their limit of trips at once. */
export function isPersonFree(person: ScheduledPerson, window: TimeWindow) {
  return !person.blocked && peakInWindow(person.bookings, window) < person.capacity
}

/**
 * "Free all day", "Busy from 15:00", "Busy until 10:00", "Free from 13:00"; for a mechanic, "2 of 3 trips in window";
 * or why they can't take a trip ("Licence expired").
 */
export function personLabel(person: ScheduledPerson, window: TimeWindow) {
  if (person.blocked) return person.blocked
  if (person.bookings.length === 0) return 'Free all day'

  if (person.capacity > 1) {
    const peak = peakInWindow(person.bookings, window)
    if (peak >= person.capacity) return `Fully booked · ${peak} of ${person.capacity} trips`
    if (peak > 0) return `${peak} of ${person.capacity} trips in window`
    return 'Free in window'
  }

  const current = person.bookings.find((b) => overlaps(b, window))
  if (current) {
    return toMinutes(current.start) <= toMinutes(window.start) ? `Busy until ${current.end}` : `Busy from ${current.start}`
  }
  const later = person.bookings.find((b) => toMinutes(b.start) >= toMinutes(window.end))
  if (later) return `Busy from ${later.start}`
  const earlier = person.bookings.at(-1)
  return earlier ? `Free from ${earlier.end}` : 'Free all day'
}
