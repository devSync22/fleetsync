import { licenceClasses, licenceClassLabels } from '@/lib/licenceClasses'
import { ApiError, apiClient } from '@/services/apiClient'
import { mockRequest } from '@/services/mockRequest'
import { serviceTypesMock } from '../mocks/referenceDataMock'
import type { LookupItem, LookupListId, ReferenceData, ServiceType, ServiceTypeInput } from '../types'

/*
 * Reference data (KAN-233 decision):
 *  - Service types belong to the Maintenance module (DI-15, not built yet). They stay on mock data, kept in memory
 *    for the session, until Maintenance serves them; the page says so.
 *  - The other lists are fixed values in the API's code (vehicle classes in Fleet, cargo types in Orders, licence
 *    classes in Auth), shown read-only here. Depots are the home bases entered on Vehicles:
 *      GET /fleet/admin/vehicles?pageSize=100   (distinct homeBase)
 * In dev, `?mock=error` previews the error state.
 */

const serviceTypes: ServiceType[] = structuredClone(serviceTypesMock)
let nextId = 100

const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase()

/** The fixed lists, as the API's enums name them (changing one is a code change, not an admin setting). */
const fixedLists: Omit<Record<LookupListId, LookupItem[]>, 'depots'> = {
  'vehicle-types': [
    { id: 'light-5', name: 'Light truck (5 t)', detail: 'Loads up to 5 tonnes', active: true },
    { id: 'heavy-9', name: 'Heavy truck (9 t)', detail: 'Loads up to 9 tonnes', active: true },
    { id: 'heavy-14', name: 'Heavy truck (14 t)', detail: 'Loads up to 14 tonnes', active: true },
  ],
  'cargo-types': [
    { id: 'pallets', name: 'Pallets', detail: 'Forklift loading', active: true },
    { id: 'bags', name: 'Bags', detail: 'Sacks of loose goods', active: true },
    { id: 'cartons', name: 'Cartons', detail: 'Hand loading, stackable', active: true },
    { id: 'loose-items', name: 'Loose items', detail: 'Irregular shapes', active: true },
  ],
  'licence-classes': licenceClasses.map((c) => ({ id: c, name: licenceClassLabels[c], detail: '', active: true })),
}

/** Depots: every home base in use on a vehicle that isn't retired, with how many vehicles are kept there. */
async function getDepots(): Promise<LookupItem[]> {
  const { data } = await apiClient.get<{ items: { homeBase: string }[] }>('/fleet/admin/vehicles', { params: { page: 1, pageSize: 100 } })
  const counts = new Map<string, number>()
  for (const v of data.items) counts.set(v.homeBase, (counts.get(v.homeBase) ?? 0) + 1)
  return [...counts.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([name, count]) => ({ id: name, name, detail: `${count} ${count === 1 ? 'vehicle' : 'vehicles'}`, active: true }))
}

export async function getReferenceData(): Promise<ReferenceData> {
  const [, depots] = await Promise.all([mockRequest(), getDepots()])
  return { serviceTypes: structuredClone(serviceTypes), lists: { ...structuredClone(fixedLists), depots } }
}

/** Creates a service type, or updates it when `id` is given. Names must be unique. */
export async function saveServiceType(input: ServiceTypeInput, id?: string): Promise<ServiceType> {
  await mockRequest()
  if (input.everyKm == null && input.everyMonths == null) {
    throw new ApiError('Give a distance, a time, or both — otherwise the service is never due.', 422)
  }
  if (serviceTypes.some((s) => s.id !== id && sameName(s.name, input.name))) {
    throw new ApiError(`A service type called “${input.name.trim()}” already exists.`, 409)
  }
  if (id) {
    const existing = serviceTypes.find((s) => s.id === id)
    if (!existing) throw new ApiError('That service type no longer exists.', 404)
    Object.assign(existing, input, { name: input.name.trim() })
    return { ...existing }
  }
  const created: ServiceType = { ...input, name: input.name.trim(), id: `SVC-${nextId++}`, active: true }
  serviceTypes.push(created)
  return created
}

export async function setServiceTypeActive(id: string, active: boolean): Promise<ServiceType> {
  await mockRequest()
  const existing = serviceTypes.find((s) => s.id === id)
  if (!existing) throw new ApiError('That service type no longer exists.', 404)
  existing.active = active
  return { ...existing }
}
