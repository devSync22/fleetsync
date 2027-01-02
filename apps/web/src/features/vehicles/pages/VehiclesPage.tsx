import { useState } from 'react'
import { Plus } from 'lucide-react'
import { Link } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { ListSearchBox } from '@/components/shared/ListSearchBox'
import { PageHeader } from '@/components/shared/PageHeader'
import { PagedListCard } from '@/components/shared/PagedListCard'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { downloadCsv } from '@/lib/csv'
import { StatusFilterCards } from '../components/StatusFilterCards'
import { VehiclesTable } from '../components/VehiclesTable'
import { useVehicles } from '../hooks/useVehicles'
import { getAllVehicles, setVehicleStatus } from '../services/vehiclesApi'
import type { Vehicle, VehicleStatus } from '../types'
import { manualStatuses, statusFilters, vehicleTypeLabel, vehicleTypes } from '../vehicleLabels'

const typeOptions = [{ id: 'all', label: 'All types' }, ...vehicleTypes.map((t) => ({ id: t.id, label: t.label }))]
// "All" hides retired vehicles; pick "Retired" to see them.
const statusOptions = statusFilters.map((f) => ({ id: f.id, label: f.id === 'all' ? 'All statuses' : f.label }))

/**
 * "Admin — Vehicles" (110:3108): every vehicle in the fleet, filterable by status, type and search. The frame's
 * "Next service" column needs service types from the Maintenance module and is left out until it exists.
 */
export function VehiclesPage() {
  const { state, retry, query, setQuery } = useVehicles()
  const statusChange = useAction(setVehicleStatus)
  const exporter = useAction(getAllVehicles)
  const [notice, setNotice] = useState<string | null>(null)
  const counts = state.status === 'success' ? state.data.statusCounts : null

  async function changeStatus(vehicle: Vehicle, status: VehicleStatus) {
    const updated = await statusChange.run(vehicle.plate, status)
    if (updated) {
      setNotice(`${updated.plate} is now marked ${manualStatuses.find((m) => m.id === status)?.label ?? status}.`)
      retry()
    }
  }

  async function exportList() {
    const rows = await exporter.run()
    if (!rows) return
    downloadCsv(
      `vehicles-${new Date().toISOString().slice(0, 10)}.csv`,
      ['Registration', 'Make', 'Model', 'Year', 'Chassis no.', 'Type', 'Capacity (t)', 'Home base', 'Odometer (km)', 'Status'],
      rows.map((v) => [v.plate, v.make, v.model, v.year, v.chassisNo, vehicleTypeLabel(v.type), v.capacityTonnes, v.homeBase, v.odometerKm, v.status]),
    )
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader
        title="Vehicles"
        description="Register and maintain every vehicle in the fleet. Drivers are matched to vehicles per trip by the Coordinator."
        actions={
          <>
            <Button type="button" variant="outline" onClick={exportList} disabled={exporter.pending}>
              {exporter.pending ? 'Exporting…' : 'Export'}
            </Button>
            <Button asChild>
              <Link to="/admin/vehicles/new">
                <Plus aria-hidden />
                Add vehicle
              </Link>
            </Button>
          </>
        }
      />

      <StatusFilterCards counts={counts} active={query.status} onChange={(status) => setQuery('status', status)} />

      {notice && <Banner tone="success" title="Status updated" message={notice} />}
      {(statusChange.error || exporter.error) && (
        <Banner tone="danger" title="Something went wrong" message={(statusChange.error ?? exporter.error)!.message} />
      )}

      <PagedListCard
        state={state}
        retry={retry}
        noun="vehicles"
        onPageChange={(page) => setQuery('page', String(page))}
        filters={
          <>
            <ListSearchBox value={query.search} onChange={(v) => setQuery('search', v, { replace: true })} placeholder="Search plate, model or chassis no." />
            <FilterSelect label="Vehicle type" value={query.type} options={typeOptions} onChange={(v) => setQuery('type', v)} className="w-[150px]" />
            <FilterSelect
              label="Status"
              value={query.status}
              options={statusOptions}
              onChange={(v) => setQuery('status', v as VehicleStatus | 'all')}
              className="w-[150px]"
            />
          </>
        }
      >
        {(page) => <VehiclesTable vehicles={page.items} onSetStatus={changeStatus} />}
      </PagedListCard>
    </div>
  )
}
