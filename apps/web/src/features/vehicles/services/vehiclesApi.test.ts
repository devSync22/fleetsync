import { afterEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import type { VehicleInput } from '../types'
import { getVehicles, updateVehicle } from './vehiclesApi'

const apiVehicle = {
  id: 'v1',
  plate: 'WP CAB-4521',
  make: 'Isuzu',
  model: 'NPR',
  modelYear: 2021,
  chassisNumber: null,
  vehicleType: 'light-5',
  capacityTonnes: 5,
  homeBase: 'Colombo depot',
  status: 'available',
  currentOdometerKm: 84200,
}

const input: VehicleInput = {
  plate: 'WP CAB-4521',
  make: ' Isuzu ',
  model: 'NPR',
  year: 2021,
  chassisNo: '  ',
  type: 'light-5',
  capacityTonnes: 5,
  homeBase: 'Colombo depot',
  odometerKm: 85000,
  status: 'available',
}

afterEach(() => vi.restoreAllMocks())

describe('vehiclesApi', () => {
  it('maps the list and its status counts from the Fleet admin endpoint', async () => {
    const get = vi.spyOn(apiClient, 'get').mockResolvedValue({
      data: {
        items: [apiVehicle],
        page: 1,
        pageSize: 8,
        totalCount: 1,
        statusCounts: { all: 3, available: 2, underMaintenance: 1, outOfService: 0, retired: 4 },
      },
    })

    const page = await getVehicles({ search: ' cab ', type: 'all', status: 'under-maintenance', page: 1 })

    expect(get).toHaveBeenCalledWith('/fleet/admin/vehicles', {
      params: { search: 'cab', type: undefined, status: 'under-maintenance', page: 1, pageSize: 8 },
    })
    expect(page.items[0]).toMatchObject({ plate: 'WP CAB-4521', year: 2021, odometerKm: 84200, type: 'light-5' })
    expect(page.statusCounts).toEqual({ all: 3, available: 2, 'under-maintenance': 1, 'out-of-service': 0, retired: 4 })
  })

  it('saves the details and only calls the status endpoint when the status changed', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({ data: apiVehicle })

    await updateVehicle('WP CAB-4521', input, 'available')
    expect(put).toHaveBeenCalledTimes(1)
    expect(put).toHaveBeenCalledWith('/fleet/admin/vehicles/WP%20CAB-4521', expect.objectContaining({ make: 'Isuzu', chassisNumber: null }))

    await updateVehicle('WP CAB-4521', { ...input, status: 'under-maintenance' }, 'available')
    expect(put).toHaveBeenLastCalledWith('/fleet/admin/vehicles/WP%20CAB-4521/status', { status: 'under-maintenance' })
  })
})
