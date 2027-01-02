import type { ModulePermissions } from './types'

/*
 * The Roles & permissions tab (57:791): what each role can do per module. Fixed product rules, not data: roles and
 * their access are decided by the team (DI-01, DI-02) and enforced by the API's policies, so the matrix lives here
 * rather than behind an endpoint. Update it together with the API policies.
 */
export const permissions: ModulePermissions[] = [
  { module: 'Orders & quotations', description: 'Place, review and price orders', access: { customer: 'own', driver: 'none', mechanic: 'none', coordinator: 'full', 'fleet-administrator': 'view', owner: 'view' } },
  { module: 'Payments & invoices', description: 'Online payment, history, invoices', access: { customer: 'own', driver: 'none', mechanic: 'none', coordinator: 'view', 'fleet-administrator': 'view', owner: 'view' } },
  { module: 'Trips', description: 'Create, assign, start, complete', access: { customer: 'view', driver: 'assigned', mechanic: 'none', coordinator: 'full', 'fleet-administrator': 'view', owner: 'view' } },
  { module: 'Vehicles', description: 'Fleet records and availability', access: { customer: 'none', driver: 'assigned', mechanic: 'view', coordinator: 'view', 'fleet-administrator': 'full', owner: 'view' } },
  { module: 'Maintenance & documents', description: 'Service records, schedules, files', access: { customer: 'none', driver: 'report', mechanic: 'full', coordinator: 'view', 'fleet-administrator': 'view', owner: 'view' } },
  { module: 'User accounts & roles', description: 'Create users, change roles', access: { customer: 'none', driver: 'none', mechanic: 'none', coordinator: 'none', 'fleet-administrator': 'full', owner: 'view' } },
  { module: 'Reference data', description: 'Service types and lookups', access: { customer: 'none', driver: 'none', mechanic: 'none', coordinator: 'none', 'fleet-administrator': 'full', owner: 'none' } },
  { module: 'Reports & export', description: 'Generate and export reports', access: { customer: 'none', driver: 'none', mechanic: 'none', coordinator: 'full', 'fleet-administrator': 'view', owner: 'full' } },
  { module: 'Audit log', description: 'System activity records', access: { customer: 'none', driver: 'none', mechanic: 'none', coordinator: 'none', 'fleet-administrator': 'full', owner: 'view' } },
  { module: 'Chat', description: 'Messages between roles', access: { customer: 'full', driver: 'full', mechanic: 'full', coordinator: 'full', 'fleet-administrator': 'none', owner: 'none' } },
]
