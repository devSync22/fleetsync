import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import type { InvoicePreview, PaymentHistoryRow, PaymentResult } from '../types'
import { InvoicePreviewCard } from './InvoicePreviewCard'
import { PaymentHistoryTable } from './PaymentHistoryTable'
import { PaymentSuccessCard } from './PaymentSuccessCard'

const paid: PaymentHistoryRow = {
  paymentId: 'PAY-2026-000017',
  dateLabel: '24 Dec',
  timeLabel: '14:05',
  orderId: 'ORD-1103',
  routeOrReason: 'Colombo → Kandy',
  amount: 27660,
  reference: '320027150501',
  status: 'paid',
  invoiceId: 'INV-2026-000001',
}
const failed: PaymentHistoryRow = {
  ...paid,
  paymentId: 'PAY-2026-000016',
  orderId: 'ORD-1105',
  routeOrReason: 'Declined by your bank',
  status: 'failed',
  invoiceId: null,
}

describe('PaymentHistoryTable', () => {
  it('shows the Invoice button only on rows with an invoice number, and downloads from it', async () => {
    const onDownload = vi.fn()
    const onSelect = vi.fn()
    render(<PaymentHistoryTable rows={[paid, failed]} selectedInvoiceId={null} onSelect={onSelect} onDownload={onDownload} />)

    expect(screen.getAllByRole('button', { name: /download invoice/i })).toHaveLength(1)
    expect(screen.getByLabelText('No invoice')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Download invoice INV-2026-000001 for ORD-1103' }))

    expect(onDownload).toHaveBeenCalledWith('INV-2026-000001')
    // The button doesn't also fire the row's click.
    expect(onSelect).not.toHaveBeenCalled()
  })

  it('selects a row with an invoice when the row is clicked', async () => {
    const onSelect = vi.fn()
    render(<PaymentHistoryTable rows={[paid]} selectedInvoiceId={null} onSelect={onSelect} onDownload={vi.fn()} />)

    await userEvent.click(screen.getByText('Colombo → Kandy'))

    expect(onSelect).toHaveBeenCalledWith('INV-2026-000001')
  })

  it('disables the button while that invoice downloads', () => {
    render(
      <PaymentHistoryTable rows={[paid]} selectedInvoiceId={null} onSelect={vi.fn()} onDownload={vi.fn()} downloadingInvoiceId="INV-2026-000001" />,
    )

    expect(screen.getByRole('button', { name: /download invoice/i })).toBeDisabled()
  })
})

describe('PaymentSuccessCard', () => {
  const result: PaymentResult = {
    paymentId: 'PAY-2026-000017',
    orderId: 'ORD-1103',
    status: 'success',
    amount: 27660,
    cardLast4: '1292',
    reference: '320027150501',
    dateLabel: '24 Dec 2026, 14:05',
    failureReason: null,
    validUntilLabel: null,
    invoiceId: 'INV-2026-000001',
  }
  const inRouter = (ui: React.ReactNode) => render(<MemoryRouter>{ui}</MemoryRouter>)

  it('offers "Download invoice" when the payment has an invoice', async () => {
    const onDownloadInvoice = vi.fn()
    inRouter(<PaymentSuccessCard result={result} onDownloadInvoice={onDownloadInvoice} />)

    await userEvent.click(screen.getByRole('button', { name: 'Download invoice' }))

    expect(onDownloadInvoice).toHaveBeenCalledWith('INV-2026-000001')
  })

  it('hides it while there is no invoice yet', () => {
    inRouter(<PaymentSuccessCard result={{ ...result, invoiceId: null }} onDownloadInvoice={vi.fn()} />)

    expect(screen.queryByRole('button', { name: 'Download invoice' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'View order' })).toBeInTheDocument()
  })

  it('shows a failed download', () => {
    inRouter(<PaymentSuccessCard result={result} downloadError={new ApiError('We couldn’t find invoice INV-2026-000001 in your account.', 404)} />)

    expect(screen.getByRole('alert')).toHaveTextContent('We couldn’t find invoice INV-2026-000001 in your account.')
  })
})

describe('InvoicePreviewCard', () => {
  const invoice: InvoicePreview = {
    invoiceNumber: 'INV-2026-000001',
    issuedLabel: '24 Dec 2026',
    billedTo: 'Lanka Tiles PLC',
    orderId: 'ORD-1103',
    tripLabel: '5 Jan trip',
    lines: [
      { label: 'Base fare', amount: 18500 },
      { label: 'Load charge', amount: 9160 },
    ],
    total: 27660,
    cardLast4: '1292',
    reference: 'PAY-2026-000017',
    status: 'paid',
  }

  it('shows the invoice, labelled "Invoice", and downloads the PDF', async () => {
    const onDownload = vi.fn()
    render(<InvoicePreviewCard invoice={invoice} onDownload={onDownload} />)

    expect(screen.getByText('Invoice')).toBeInTheDocument()
    expect(screen.queryByText('Tax invoice')).not.toBeInTheDocument()
    expect(screen.getByText('INV-2026-000001')).toBeInTheDocument()
    expect(screen.getByText('Lanka Tiles PLC')).toBeInTheDocument()
    expect(screen.getByText('ORD-1103 · 5 Jan trip')).toBeInTheDocument()
    expect(screen.getByText('Card ending 1292 · ref PAY-2026-000017')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Download invoice (PDF)' }))

    expect(onDownload).toHaveBeenCalledOnce()
  })

  it('shows line amounts and the total with two decimals, like the PDF', () => {
    render(<InvoicePreviewCard invoice={{ ...invoice, lines: [{ label: 'Base fare', amount: 18500.5 }, { label: 'Load charge', amount: 9160 }], total: 27660.5 }} />)

    expect(screen.getByText('18,500.50')).toBeInTheDocument()
    expect(screen.getByText('9,160.00')).toBeInTheDocument()
    expect(screen.getByText('LKR 27,660.50')).toBeInTheDocument()
  })

  it('leaves out the card when PayHere sent none', () => {
    render(<InvoicePreviewCard invoice={{ ...invoice, cardLast4: null }} />)

    expect(screen.getByText('ref PAY-2026-000017')).toBeInTheDocument()
  })

  it('keeps the empty state when nothing with an invoice is selected', () => {
    render(<InvoicePreviewCard invoice={null} />)

    expect(screen.getByText('No invoice selected')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Download invoice (PDF)' })).not.toBeInTheDocument()
  })

  it('shows a failed download above the button', () => {
    render(<InvoicePreviewCard invoice={invoice} downloadError={new ApiError('We couldn’t find invoice INV-2026-000001 in your account.', 404)} />)

    expect(screen.getByRole('alert')).toHaveTextContent('Couldn’t download the invoice')
  })
})
