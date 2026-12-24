import { StatusBadge } from '@/components/shared/StatusBadge'
import { EMAIL_STATUS_META } from '../emailStatuses'
import type { EmailDeliveryStatus } from '../types'

export function EmailStatusBadge({ status }: { status: EmailDeliveryStatus }) {
  const meta = EMAIL_STATUS_META[status]
  return <StatusBadge tone={meta.tone}>{meta.label}</StatusBadge>
}
