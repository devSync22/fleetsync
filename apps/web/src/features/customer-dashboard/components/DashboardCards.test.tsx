import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import type { ActiveTrip, RecentPayment } from '../types'
import { ActiveTripCard } from './ActiveTripCard'
import { RecentPaymentsCard } from './RecentPaymentsCard'

const trip: ActiveTrip = {
  orderId: 'ORD-1099',
  tripId: 'TRP-2202',
  steps: [
    { label: 'Assigned', timeLabel: '15 Dec, 16:40', done: true },
    { label: 'Started by the driver', timeLabel: 'Today, 08:15', done: true },
    { label: 'Completed', timeLabel: 'Not yet', done: false },
  ],
  route: 'Colombo → Kurunegala',
  vehicle: 'WP LC-4410',
  driver: 'Kasun Perera',
  tripWindow: '08:00 – 13:00',
}

const inRouter = (ui: React.ReactNode) => render(<MemoryRouter>{ui}</MemoryRouter>)

describe('ActiveTripCard', () => {
  it('shows the vehicle, driver and window', () => {
    inRouter(<ActiveTripCard trip={trip} />)

    expect(screen.getByText('ORD-1099 · TRP-2202')).toBeInTheDocument()
    expect(screen.getByText('WP LC-4410')).toBeInTheDocument()
    expect(screen.getByText('Kasun Perera')).toBeInTheDocument()
    expect(screen.getByText('08:00 – 13:00')).toBeInTheDocument()
  })

  it('hides what the API doesn’t know', () => {
    inRouter(<ActiveTripCard trip={{ ...trip, tripId: null, vehicle: null, driver: null, tripWindow: null }} />)

    expect(screen.getByText('ORD-1099')).toBeInTheDocument()
    expect(screen.queryByText('Vehicle')).not.toBeInTheDocument()
    expect(screen.queryByText('Driver')).not.toBeInTheDocument()
    expect(screen.queryByText('Trip window')).not.toBeInTheDocument()
    expect(screen.getByText('Route')).toBeInTheDocument()
  })
})

describe('RecentPaymentsCard', () => {
  const payment: RecentPayment = { orderId: 'ORD-1040', paidLabel: 'Paid 15 Dec', amount: 27660, invoiceId: null }

  it('hides the Invoice button while there is no invoice', () => {
    inRouter(<RecentPaymentsCard payments={[payment]} />)

    expect(screen.getByText('ORD-1040')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /invoice/i })).not.toBeInTheDocument()
  })

  it('downloads the invoice once there is one', async () => {
    const onDownloadInvoice = vi.fn()
    inRouter(<RecentPaymentsCard payments={[{ ...payment, invoiceId: 'INV-2026-000001' }]} onDownloadInvoice={onDownloadInvoice} />)

    await userEvent.click(screen.getByRole('button', { name: 'Download invoice INV-2026-000001 for ORD-1040' }))

    expect(onDownloadInvoice).toHaveBeenCalledWith('INV-2026-000001')
  })

  it('disables the button while its invoice downloads', () => {
    inRouter(
      <RecentPaymentsCard payments={[{ ...payment, invoiceId: 'INV-2026-000001' }]} downloadingInvoiceId="INV-2026-000001" />,
    )

    expect(screen.getByRole('button', { name: /INV-2026-000001/ })).toBeDisabled()
  })

  it('shows a failed download', () => {
    inRouter(
      <RecentPaymentsCard
        payments={[{ ...payment, invoiceId: 'INV-2026-000001' }]}
        downloadError={new ApiError('We couldn’t find invoice INV-2026-000001 in your account.', 404)}
      />,
    )

    expect(screen.getByRole('alert')).toHaveTextContent('We couldn’t find invoice INV-2026-000001 in your account.')
  })

  it('says so when there are no payments yet', () => {
    inRouter(<RecentPaymentsCard payments={[]} />)

    expect(screen.getByText('No payments yet')).toBeInTheDocument()
  })
})
