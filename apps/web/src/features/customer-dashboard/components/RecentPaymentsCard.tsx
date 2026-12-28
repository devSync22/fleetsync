import { CreditCard } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { EmptyState } from '@/components/shared/EmptyState'
import { SectionCard } from '@/components/shared/SectionCard'
import type { ApiError } from '@/services/apiClient'
import type { RecentPayment } from '../types'
import { RecentPaymentRow } from './RecentPaymentRow'

type RecentPaymentsCardProps = {
  payments: RecentPayment[]
  onDownloadInvoice?: (invoiceId: string) => void
  /** The invoice being downloaded, if any. */
  downloadingInvoiceId?: string | null
  downloadError?: ApiError | null
}

/** "Recent payments": the newest paid orders; each with an invoice has an Invoice button that downloads the PDF. */
export function RecentPaymentsCard({ payments, onDownloadInvoice, downloadingInvoiceId = null, downloadError = null }: RecentPaymentsCardProps) {
  return (
    <SectionCard title="Recent payments" link={{ label: 'All payments', to: '/customer/payments' }}>
      {downloadError && (
        <div className="border-b px-5 py-3">
          <Banner tone="danger" title="Couldn’t download the invoice" message={downloadError.message} />
        </div>
      )}
      {payments.length > 0 ? (
        <ul>
          {payments.map((payment) => (
            <RecentPaymentRow
              key={`${payment.orderId}-${payment.paidLabel}`}
              payment={payment}
              onDownload={onDownloadInvoice}
              downloading={payment.invoiceId !== null && payment.invoiceId === downloadingInvoiceId}
            />
          ))}
        </ul>
      ) : (
        <EmptyState
          bare
          icon={CreditCard}
          title="No payments yet"
          description="When you pay for an accepted quotation, the payment and its invoice show here."
        />
      )}
    </SectionCard>
  )
}
