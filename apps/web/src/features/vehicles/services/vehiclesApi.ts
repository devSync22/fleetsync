import { PAGE_SIZE } from '@/lib/paging'
import { apiClient } from '@/services/apiClient'
import type { Vehicle, VehicleInput, VehiclesPage, VehiclesQuery, VehicleStatus, VehicleType } from '../types'

/*
 * The Fleet Administrator's Manage Vehicles, from the Fleet module (KAN-233), addressed by plate:
 *   GET  /fleet/admin/vehicles?search&type&status&page&pageSize   list + counts per status (retired only when asked)
 *   GET  /fleet/admin/vehicles/{plate}                            one vehicle
 *   POST /fleet/admin/vehicles                                    add (status Available, first odometer reading)
 *   PUT  /fleet/admin/vehicles/{plate}                            edit (plate fixed; a higher odometer = new reading)
 *   PUT  /fleet/admin/vehicles/{plate}/status   { status }        available / under-maintenance / out-of-service / retired
 */

// ---- API shapes -----------------------------------------------------------------

type ApiVehicle = {
  id: string
  plate: string
  make: string | null
  model: string
  modelYear: number | null
  chassisNumber: string | null
  vehicleType: VehicleType
  capacityTonnes: number
  homeBase: string
  status: VehicleStatus
  currentOdometerKm: number
}

type ApiVehicleList = {
  items: ApiVehicle[]
  page: number
  pageSize: number
  totalCount: number
  statusCounts: { all: number; available: number; underMaintenance: number; outOfService: number; retired: number }
}

// ---- Mapping --------------------------------------------------------------------

function toVehicle(v: ApiVehicle): Vehicle {
  return {
    plate: v.plate,
    make: v.make,
    model: v.model,
    year: v.modelYear,
    chassisNo: v.chassisNumber,
    type: v.vehicleType,
    capacityTonnes: v.capacityTonnes,
    homeBase: v.homeBase,
    odometerKm: v.currentOdometerKm,
    status: v.status,
  }
}

/** The form's values as the API's save body (blank optional fields become null). */
function toBody(input: VehicleInput) {
  return {
    plate: input.plate.trim(),
    make: input.make.trim() || null,
    model: input.model.trim(),
    modelYear: input.year,
    chassisNumber: input.chassisNo.trim() || null,
    vehicleType: input.type,
    capacityTonnes: input.capacityTonnes,
    homeBase: input.homeBase.trim(),
    odometerKm: input.odometerKm,
  }
}

const vehicleUrl = (plate: string) => `/fleet/admin/vehicles/${encodeURIComponent(plate)}`

// ---- Calls ----------------------------------------------------------------------

export async function getVehicles(query: VehiclesQuery): Promise<VehiclesPage> {
  const { data } = await apiClient.get<ApiVehicleList>('/fleet/admin/vehicles', {
    params: {
      search: query.search.trim() || undefined,
      type: query.type === 'all' ? undefined : query.type,
      status: query.status === 'all' ? undefined : query.status,
      page: query.page,
      pageSize: PAGE_SIZE,
    },
  })
  const c = data.statusCounts
  return {
    items: data.items.map(toVehicle),
    total: data.totalCount,
    page: data.page,
    pageSize: data.pageSize,
    pageCount: Math.max(1, Math.ceil(data.totalCount / data.pageSize)),
    statusCounts: {
      all: c.all,
      available: c.available,
      'under-maintenance': c.underMaintenance,
      'out-of-service': c.outOfService,
      retired: c.retired,
    },
  }
}

export async function getVehicle(plate: string): Promise<Vehicle> {
  const { data } = await apiClient.get<ApiVehicle>(vehicleUrl(plate))
  return toVehicle(data)
}

export async function setVehicleStatus(plate: string, status: VehicleStatus): Promise<Vehicle> {
  const { data } = await apiClient.put<ApiVehicle>(`${vehicleUrl(plate)}/status`, { status })
  return toVehicle(data)
}

/** Adds the vehicle; a status other than Available is set straight after (new vehicles start Available). */
export async function createVehicle(input: VehicleInput): Promise<Vehicle> {
  const { data } = await apiClient.post<ApiVehicle>('/fleet/admin/vehicles', toBody(input))
  return input.status === 'available' ? toVehicle(data) : setVehicleStatus(data.plate, input.status)
}

/** Saves the details, then the status if it changed (two calls: the status has its own endpoint). */
export async function updateVehicle(plate: string, input: VehicleInput, currentStatus: VehicleStatus): Promise<Vehicle> {
  const { data } = await apiClient.put<ApiVehicle>(vehicleUrl(plate), toBody(input))
  return input.status === currentStatus ? toVehicle(data) : setVehicleStatus(data.plate, input.status)
}

/** Every vehicle that isn't retired (100 per request), for the Export button. */
export async function getAllVehicles(): Promise<Vehicle[]> {
  const vehicles: Vehicle[] = []
  for (let page = 1; ; page += 1) {
    const { data } = await apiClient.get<ApiVehicleList>('/fleet/admin/vehicles', { params: { page, pageSize: 100 } })
    vehicles.push(...data.items.map(toVehicle))
    if (data.items.length === 0 || page * 100 >= data.totalCount) break
  }
  return vehicles
}
