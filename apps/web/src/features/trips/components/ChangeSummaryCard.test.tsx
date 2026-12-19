import { render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import type { AssignmentChange, DriverCandidate, MechanicCandidate, VehicleCandidate } from '../types'
import { ChangeSummaryCard } from './ChangeSummaryCard'

const trip: AssignmentChange = {
  tripId: 'TRP-2308',
  orderId: 'ORD-1050',
  customerName: 'Kandy Builders',
  route: 'Colombo 10 → Negombo',
  status: 'assigned',
  canChange: true,
  plannedStart: '2026-12-22T03:00:00.000Z',
  plannedEnd: '2026-12-22T07:30:00.000Z',
  tripWindow: '22 Dec, 08:30 – 13:00',
  weightTonnes: 2.1,
  vehicleTypeLabel: 'Light · 5 t',
  current: { vehicleId: 'v1', driverUserId: 'd1', mechanicUserId: 'm1' },
  currentNames: { vehicle: 'WP LH-2045', driver: 'Test Driver', mechanic: 'Test Mechanic' },
}

const vehicle = (id: string, plate: string): VehicleCandidate => ({
  id,
  plate,
  model: 'Isuzu Elf',
  vehicleType: 'light-5',
  capacityTonnes: 3.5,
  homeBase: 'Colombo',
  odometerKm: 1000,
  available: true,
  status: 'available',
  reason: null,
})
const driver = {
  id: 'd1', name: 'Test Driver', initials: 'TD', phone: null, licenceClass: 'heavy', licence: 'Heavy',
  lastTripEnded: 'No trips yet', tripsThisWeek: 0, available: true, status: 'available', reason: null,
} as DriverCandidate
const mechanic = {
  id: 'm1', name: 'Test Mechanic', initials: 'TM', phone: null, overlappingTrips: 0, maxTrips: 3,
  available: true, status: 'available', reason: null,
} as MechanicCandidate

function renderCard(props: { vehicle: VehicleCandidate; reason?: string; newWindow?: string | null; status?: AssignmentChange['status'] }) {
  render(
    <ChangeSummaryCard
      trip={{ ...trip, status: props.status ?? 'assigned' }}
      vehicle={props.vehicle}
      driver={driver}
      mechanic={mechanic}
      newWindow={props.newWindow ?? null}
      reason={props.reason ?? ''}
      onReasonChange={vi.fn()}
      pending={false}
      error={null}
      onSave={vi.fn()}
      onCancel={vi.fn()}
    />,
  )
  return screen.getByRole('button', { name: /save changes|assign trip/i })
}

describe('ChangeSummaryCard', () => {
  it('keeps Save disabled while nothing has changed', () => {
    expect(renderCard({ vehicle: vehicle('v1', 'WP LH-2045'), reason: 'x' })).toBeDisabled()
    expect(screen.getByText(/pick a different vehicle, driver or mechanic/i)).toBeInTheDocument()
  })

  it('asks for a reason once something changed on an assigned trip', () => {
    expect(renderCard({ vehicle: vehicle('v2', 'CP LH-1907') })).toBeDisabled()
    expect(screen.getByText(/give a reason for the change/i)).toBeInTheDocument()
    expect(screen.getByText('Before: WP LH-2045')).toBeInTheDocument()
  })

  it('enables Save with a change and a reason', () => {
    expect(renderCard({ vehicle: vehicle('v2', 'CP LH-1907'), reason: 'Lorry needs a service' })).toBeEnabled()
  })

  it('counts checked new times as a change', () => {
    expect(renderCard({ vehicle: vehicle('v1', 'WP LH-2045'), reason: 'Customer asked', newWindow: '23 Dec, 08:30 – 13:00' })).toBeEnabled()
  })

  it('needs no reason to assign a draft', () => {
    expect(renderCard({ vehicle: vehicle('v1', 'WP LH-2045'), status: 'draft' })).toBeEnabled()
  })
})
