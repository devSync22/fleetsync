import type { ServiceType } from '../types'

/**
 * Service types from "Admin — Reference data / Service types" (113:3243), used until the Maintenance module serves
 * them (DI-15).
 */
export const serviceTypesMock: ServiceType[] = [
  { id: 'SVC-01', name: 'Engine oil & filter', note: 'Most common service', everyKm: 5000, everyMonths: 3, appliesTo: 'All vehicle types', typicalCost: 18500, active: true },
  { id: 'SVC-02', name: 'Brake inspection', note: 'Pads, discs and fluid', everyKm: 20000, everyMonths: 12, appliesTo: 'All vehicle types', typicalCost: 12000, active: true },
  { id: 'SVC-03', name: 'Tyre rotation', note: 'Even tyre wear', everyKm: 10000, everyMonths: null, appliesTo: 'Trucks, vans', typicalCost: 4500, active: true },
  { id: 'SVC-04', name: 'Air filter replacement', note: 'Engine air intake', everyKm: 15000, everyMonths: null, appliesTo: 'All vehicle types', typicalCost: 6800, active: true },
  { id: 'SVC-05', name: 'Major service', note: 'Full inspection', everyKm: 100000, everyMonths: 24, appliesTo: 'Heavy trucks', typicalCost: 145000, active: true },
  { id: 'SVC-06', name: 'Revenue licence renewal', note: 'Government requirement', everyKm: null, everyMonths: 12, appliesTo: 'All vehicle types', typicalCost: 9200, active: true },
  { id: 'SVC-07', name: 'Emission test', note: 'Government requirement', everyKm: null, everyMonths: 12, appliesTo: 'All vehicle types', typicalCost: 1800, active: true },
  { id: 'SVC-08', name: 'Fire extinguisher check', note: 'Replaced by safety audit', everyKm: null, everyMonths: 6, appliesTo: 'Heavy trucks', typicalCost: 2500, active: false },
]
