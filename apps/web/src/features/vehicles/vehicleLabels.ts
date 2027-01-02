import type { VehicleStatus, VehicleType } from './types'

/** Vehicle classes with the hint shown in the type picker (Add vehicle, 378:7357), as the Fleet module names them. */
export const vehicleTypes: { id: VehicleType; label: string; hint: string }[] = [
  { id: 'light-5', label: 'Light truck (5 t)', hint: 'Loads up to 5 tonnes' },
  { id: 'heavy-9', label: 'Heavy truck (9 t)', hint: 'Loads up to 9 tonnes' },
  { id: 'heavy-14', label: 'Heavy truck (14 t)', hint: 'Loads up to 14 tonnes' },
]

export const vehicleTypeLabel = (type: VehicleType) => vehicleTypes.find((t) => t.id === type)?.label ?? type

/** Status cards across the top of the Vehicles page. Trip-based states live on the Availability page (DI-48). */
export const statusFilters: { id: VehicleStatus | 'all'; label: string; dot: string | null }[] = [
  { id: 'all', label: 'All vehicles', dot: null },
  { id: 'available', label: 'Available', dot: 'bg-success' },
  { id: 'under-maintenance', label: 'Under maintenance', dot: 'bg-pending' },
  { id: 'out-of-service', label: 'Out of service', dot: 'bg-danger' },
  { id: 'retired', label: 'Retired', dot: 'bg-muted-foreground' },
]

/** Options of "Operating status" on the form. Retiring is final: a retired vehicle can't be edited or brought back. */
export const manualStatuses: { id: VehicleStatus; label: string; hint: string }[] = [
  { id: 'available', label: 'Available', hint: 'Can be assigned to trips' },
  { id: 'under-maintenance', label: 'Under maintenance', hint: 'Hidden from trips until it is ready' },
  { id: 'out-of-service', label: 'Out of service', hint: 'Off the road for now' },
  { id: 'retired', label: 'Retired', hint: 'Sold or scrapped. This is final' },
]
