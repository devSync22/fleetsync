import { Loader2 } from 'lucide-react'
import { Link } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { KeyValueRow } from '@/components/shared/KeyValueRow'
import { Button } from '@/components/ui/button'
import { formatLKR } from '@/lib/utils'
import type { ApiError } from '@/services/apiClient'
import type { PaymentSummary } from '../types'

type PaymentSummaryCardProps = {
  summary: PaymentSummary
  paying: boolean
  error: ApiError | null
  /** The customer closed PayHere's window without paying. */
  dismissed?: boolean
  onPay: () => void
}

function errorTitle(error: ApiError) {
  if (error.status === 503) return 'Online payment isn’t available'
  if (error.status === 409) return 'This order can’t be paid now'
  return 'Couldn’t start the payment'
}

/** "Payment summary": what is paid for, the total, "Pay LKR …" and "Back to quotation". */
export function PaymentSummaryCard({ summary, paying, error, dismissed = false, onPay }: PaymentSummaryCardProps) {
  return (
    <section className="flex flex-col gap-3.5 rounded-xl border bg-card p-5">
      <h2 className="text-[15px] font-semibold">Payment summary</h2>
      <dl className="flex flex-col gap-3.5">
        <KeyValueRow label="Order" mono>
          {summary.orderId}
        </KeyValueRow>
        <KeyValueRow label="Route">{summary.route}</KeyValueRow>
        <KeyValueRow label="Pickup">{summary.pickupLabel}</KeyValueRow>
        <KeyValueRow label="Fare quotation" mono>
          {formatLKR(summary.quotationAmount)}
        </KeyValueRow>
      </dl>
      <hr className="border-border" />
      <div className="flex items-center gap-3">
        <p className="flex-1 text-[15px] font-semibold">Total to pay</p>
        <p className="font-mono text-lg font-medium whitespace-nowrap">{formatLKR(summary.total)}</p>
      </div>

      {error && (
        <Banner
          tone={error.status === 409 || error.status === 503 ? 'pending' : 'danger'}
          title={errorTitle(error)}
          message={error.message}
          action={
            error.errorCode === 'payments.already_paid' ? (
              <Button asChild variant="outline" size="sm">
                <Link to={`/customer/orders/${summary.orderId}`}>View order</Link>
              </Button>
            ) : undefined
          }
        />
      )}

      {dismissed && !error && (
        <Banner
          tone="info"
          title="Payment window closed"
          message="You closed PayHere’s window before paying, so no money was taken. You can pay again whenever you’re ready."
        />
      )}

      <Button type="button" className="w-full" onClick={onPay} disabled={paying}>
        {paying ? (
          <>
            <Loader2 className="animate-spin" aria-hidden />
            Waiting for PayHere…
          </>
        ) : (
          `Pay ${formatLKR(summary.total)}`
        )}
      </Button>
      <Button asChild variant="ghost" className="w-full text-brand hover:text-brand">
        <Link to={`/customer/quotations/${summary.orderId}`}>Back to quotation</Link>
      </Button>
    </section>
  )
}
