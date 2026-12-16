import { apiClient } from '@/services/apiClient'
import type { DaySchedule, ScheduledPerson, ScheduledVehicle } from '../types'

/*
 * The Availability page, backed by GET /api/availability/day (docs/design/trips-availability-plan.md §7): every
 * vehicle, active driver and active mechanic with their trips and workshop time on one Sri Lankan day.
 */

// ---- What the API sends ------------------------------------------------------

type ApiLicenceClass = 'light' | 'light-lorry' | 'heavy' | 'heavy-trailer'

export interface ApiDayBooking {
  kind: 'trip' | 'service'
  label: string
  tripNumber: string | null
  tripStatus: string | null
  start: string
  end: string
  startTime: string
  endTime: string
}

export interface ApiAvailabilityDay {
  date: string
  dayStart: string
  dayEnd: string
  turnaroundMinutes: number
  maxTripsPerMechanic: number
  vehicles: {
    vehicleId: string
    plate: string
    model: string
    vehicleType: string
    capacityTonnes: number
    homeBase: string
    status: string
    bookings: ApiDayBooking[]
  }[]
  drivers: {
    userId: string
    fullName: string
    initials: string
    licenceClass: ApiLicenceClass
    licenceExpiry: string | null
    licenceValid: boolean
    bookings: ApiDayBooking[]
  }[]
  mechanics: {
    userId: string
    fullName: string
    initials: string
    peakOverlappingTrips: number
    bookings: ApiDayBooking[]
  }[]
}

// ---- Mapping -----------------------------------------------------------------

const licenceLabels: Record<ApiLicenceClass, string> = {
  light: 'Light vehicle licence',
  'light-lorry': 'Light lorry licence',
  heavy: 'Heavy vehicle licence',
  'heavy-trailer': 'Heavy trailer licence',
}

const times = (bookings: ApiDayBooking[]) => bookings.map((b) => ({ start: b.startTime, end: b.endTime }))

export function toDaySchedule(data: ApiAvailabilityDay): DaySchedule {
  const vehicles: ScheduledVehicle[] = data.vehicles.map((v) => ({
    id: v.vehicleId,
    plate: v.plate,
    model: v.model,
    capacityTonnes: v.capacityTonnes,
    homeBase: v.homeBase,
    bookings: v.bookings.map((b) => ({ kind: b.kind, label: b.label, start: b.startTime, end: b.endTime })),
  }))

  const drivers: ScheduledPerson[] = data.drivers.map((d) => {
    const blocked = d.licenceValid ? null : d.licenceExpiry ? 'Licence expired' : 'Licence expiry not recorded'
    return {
      id: d.userId,
      name: d.fullName,
      initials: d.initials,
      detail: licenceLabels[d.licenceClass] ?? d.licenceClass,
      bookings: times(d.bookings),
      capacity: 1,
      blocked,
    }
  })

  const max = data.maxTripsPerMechanic
  const mechanics: ScheduledPerson[] = data.mechanics.map((m) => ({
    id: m.userId,
    name: m.fullName,
    initials: m.initials,
    detail:
      m.peakOverlappingTrips > 0
        ? `Up to ${m.peakOverlappingTrips} of ${max} trips at once today`
        : `Can cover ${max} trips at once`,
    bookings: times(m.bookings),
    capacity: max,
    blocked: null,
  }))

  return { date: data.date, vehicles, drivers, mechanics }
}

/** Bookings for every vehicle, driver and mechanic on one day ("2026-12-16", a Sri Lankan date). */
export async function getDaySchedule(date: string): Promise<DaySchedule> {
  const { data } = await apiClient.get<ApiAvailabilityDay>('/availability/day', { params: { date } })
  return toDaySchedule(data)
}
