import { Loader2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { formatLKR } from '@/lib/utils'
import type { RecentPayment } from '../types'

type RecentPaymentRowProps = {
  payment: RecentPayment
  /** Downloads the invoice PDF; the Invoice button shows only when the payment has an invoice. */
  onDownload?: (invoiceId: string) => void
  downloading?: boolean
}

export function RecentPaymentRow({ payment, onDownload, downloading = false }: RecentPaymentRowProps) {
  const { invoiceId } = payment
  return (
    <li className="flex items-center gap-3 border-b px-5 py-3 last:border-b-0">
      <div className="flex min-w-0 flex-1 flex-col gap-px">
        <span className="font-mono text-sm font-medium">{payment.orderId}</span>
        <span className="text-xs text-muted-foreground">{payment.paidLabel}</span>
      </div>
      <span className="font-mono text-[13px] font-medium whitespace-nowrap">{formatLKR(payment.amount)}</span>
      {invoiceId && (
        <Button
          type="button"
          variant="ghost"
          size="sm"
          className="text-brand hover:text-brand"
          aria-label={`Download invoice ${invoiceId} for ${payment.orderId}`}
          disabled={downloading}
          onClick={() => onDownload?.(invoiceId)}
        >
          {downloading && <Loader2 className="animate-spin" aria-hidden />}
          Invoice
        </Button>
      )}
    </li>
  )
}
