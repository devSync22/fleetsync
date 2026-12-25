import type { Paged } from '@/lib/paging'

/** The Fleet module's vehicle classes (shared with Orders and Trips): 5 t light, 9 t heavy, 14 t heavy. */
export type VehicleType = 'light-5' | 'heavy-9' | 'heavy-14'

/**
 * The status the Fleet Administrator sets. Trip-based states ("on trip", "trip scheduled") belong to the Trips module
 * and show on the coordinator's Availability page, not here (DI-48). Retired is final.
 */
export type VehicleStatus = 'available' | 'under-maintenance' | 'out-of-service' | 'retired'

export type Vehicle = {
  /** Registration number, unique: "WP CAB-4521". */
  plate: string
  make: string | null
  model: string
  /** Year of manufacture; null for vehicles added before the form asked for it. */
  year: number | null
  chassisNo: string | null
  type: VehicleType
  capacityTonnes: number
  /** Where the vehicle is kept: "Colombo depot". */
  homeBase: string
  odometerKm: number
  status: VehicleStatus
}

export type VehiclesQuery = { search: string; type: VehicleType | 'all'; status: VehicleStatus | 'all'; page: number }

/** Counts per status for the filter cards ("all" leaves retired vehicles out, like the default list). */
export type VehiclesPage = Paged<Vehicle> & { statusCounts: Record<VehicleStatus | 'all', number> }

/** What the Add / Edit vehicle form sends. On an edit the plate is ignored and the odometer may only go up. */
export type VehicleInput = {
  plate: string
  make: string
  model: string
  year: number | null
  chassisNo: string
  type: VehicleType
  capacityTonnes: number
  homeBase: string
  odometerKm: number
  status: VehicleStatus
}
