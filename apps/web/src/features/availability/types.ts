/** Times are Sri Lankan "HH:MM" on the selected day, clipped to it ("00:00" / "24:00" past midnight). */
export interface Booking {
  kind: 'trip' | 'service'
  /** Trip number for trips; "Service" or "Out of service" for a vehicle in the workshop. */
  label: string
  start: string
  end: string
}

export interface ScheduledVehicle {
  id: string
  plate: string
  model: string
  capacityTonnes: number
  homeBase: string
  bookings: Booking[]
}

export interface ScheduledPerson {
  id: string
  name: string
  initials: string
  /** "Heavy licence", "Up to 2 of 3 trips at once today". */
  detail: string
  bookings: { start: string; end: string }[]
  /** Trips they can be on at the same time: 1 for a driver, the mechanic limit for a mechanic (DI-09). */
  capacity: number
  /** Why they can't take a trip at all that day (e.g. "Licence expired"); null when they can. */
  blocked: string | null
}

export interface DaySchedule {
  date: string
  vehicles: ScheduledVehicle[]
  drivers: ScheduledPerson[]
  mechanics: ScheduledPerson[]
}

export type VehicleWindowStatus = 'free' | 'busy' | 'maintenance'

export interface TimeWindow {
  id: string
  label: string
  start: string
  end: string
}
