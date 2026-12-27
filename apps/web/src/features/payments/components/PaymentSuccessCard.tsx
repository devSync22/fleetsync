import { Check, Loader2 } from 'lucide-react'
import { Link } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { KeyValueRow } from '@/components/shared/KeyValueRow'
import { Button } from '@/components/ui/button'
import { formatLKR } from '@/lib/utils'
import type { ApiError } from '@/services/apiClient'
import type { PaymentResult } from '../types'
import { ResultCard } from './ResultCard'

type PaymentSuccessCardProps = {
  result: PaymentResult
  /** Downloads the invoice PDF; the button shows only when the payment has an invoice. */
  onDownloadInvoice?: (invoiceNumber: string) => void
  downloadingInvoice?: boolean
  downloadError?: ApiError | null
}

/** "Customer — Payment / Success" (161:6347). */
export function PaymentSuccessCard({ result, onDownloadInvoice, downloadingInvoice = false, downloadError = null }: PaymentSuccessCardProps) {
  const { invoiceId } = result
  return (
    <ResultCard
      icon={Check}
      tone="success"
      title="Payment successful"
      message={`We received ${formatLKR(result.amount)} for ${result.orderId}. The coordinator will now schedule your trip and assign a vehicle and driver.`}
    >
      <dl className="flex w-full flex-col gap-2.5 rounded-[10px] bg-background px-4 py-3.5">
        <KeyValueRow label="Amount" mono>
          {formatLKR(result.amount)}
        </KeyValueRow>
        {result.cardLast4 && <KeyValueRow label="Paid with">Card ending {result.cardLast4}</KeyValueRow>}
        <KeyValueRow label="Reference" mono>
          {result.reference}
        </KeyValueRow>
        <KeyValueRow label="Date">{result.dateLabel}</KeyValueRow>
      </dl>
      {downloadError && <Banner tone="danger" title="Couldn’t download the invoice" message={downloadError.message} className="w-full" />}
      <div className="flex w-full flex-wrap gap-2.5">
        {invoiceId && (
          <Button
            type="button"
            variant="outline"
            className="min-w-[160px] flex-1"
            disabled={downloadingInvoice}
            onClick={() => onDownloadInvoice?.(invoiceId)}
          >
            {downloadingInvoice && <Loader2 className="animate-spin" aria-hidden />}
            Download invoice
          </Button>
        )}
        <Button asChild className="min-w-[160px] flex-1">
          <Link to={`/customer/orders/${result.orderId}`}>View order</Link>
        </Button>
      </div>
    </ResultCard>
  )
}
