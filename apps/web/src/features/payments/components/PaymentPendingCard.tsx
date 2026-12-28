import { Clock, Loader2 } from 'lucide-react'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { formatLKR } from '@/lib/utils'
import type { PaymentResult } from '../types'
import { ResultCard } from './ResultCard'

type PaymentPendingCardProps = {
  result: PaymentResult
  /** True once the page stopped asking (time limit reached) without an outcome from PayHere. */
  stillProcessing?: boolean
  onCheckAgain?: () => void
}

/** Not in Figma: shown while PayHere's outcome is not known yet; the page keeps checking for a while. */
export function PaymentPendingCard({ result, stillProcessing = false, onCheckAgain }: PaymentPendingCardProps) {
  if (stillProcessing) {
    return (
      <div role="status" aria-live="polite">
        <ResultCard
          icon={Clock}
          tone="info"
          title="Your payment is still processing"
          message={`We haven’t heard back from PayHere about your payment of ${formatLKR(result.amount)} for ${result.orderId} yet. Don’t pay again: check back in a few minutes, or open the order to see its payment status.`}
        >
          <div className="flex w-full flex-wrap gap-2.5">
            <Button type="button" variant="outline" className="min-w-[160px] flex-1" onClick={onCheckAgain}>
              Check again
            </Button>
            <Button asChild className="min-w-[160px] flex-1">
              <Link to={`/customer/orders/${result.orderId}`}>View order</Link>
            </Button>
          </div>
        </ResultCard>
      </div>
    )
  }

  return (
    <div role="status" aria-live="polite">
      <ResultCard
        icon={Loader2}
        spinning
        tone="info"
        title="Confirming your payment…"
        message={`PayHere is confirming your payment of ${formatLKR(result.amount)} for ${result.orderId}. This usually takes a few seconds. Please keep this page open.`}
      />
    </div>
  )
}
