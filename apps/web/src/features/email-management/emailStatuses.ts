import { Clock, Inbox, MailCheck, MailX, RefreshCw, Send, Ban, type LucideIcon } from 'lucide-react'
import type { EmailDeliveryStatus, EmailRecipient, EmailStatusCounts, EmailStatusFilter } from './types'

export type EmailBadgeTone = 'neutral' | 'accent' | 'info' | 'success' | 'pending' | 'danger'

export const EMAIL_STATUS_META: Record<EmailDeliveryStatus, { label: string; tone: EmailBadgeTone }> = {
  queued: { label: 'Queued', tone: 'pending' },
  sending: { label: 'Sending', tone: 'info' },
  retrying: { label: 'Retrying', tone: 'pending' },
  sent: { label: 'Sent', tone: 'success' },
  failed: { label: 'Failed', tone: 'danger' },
  cancelled: { label: 'Cancelled', tone: 'neutral' },
}

export interface EmailTabDefinition {
  id: EmailStatusFilter
  label: string
  empty: {
    icon: LucideIcon
    title: string
    description: string
  }
}

export const EMAIL_STATUS_TABS: EmailTabDefinition[] = [
  {
    id: 'all',
    label: 'All',
    empty: {
      icon: Inbox,
      title: 'No email logs yet',
      description: 'Outbound emails queued by modules or test dispatches will appear here.',
    },
  },
  {
    id: 'queued',
    label: 'Queued',
    empty: {
      icon: Clock,
      title: 'No queued emails',
      description: 'There are currently no emails waiting for initial dispatch.',
    },
  },
  {
    id: 'sending',
    label: 'Sending',
    empty: {
      icon: Send,
      title: 'No emails currently sending',
      description: 'Emails actively in transit through the mail transport appear here.',
    },
  },
  {
    id: 'retrying',
    label: 'Retrying',
    empty: {
      icon: RefreshCw,
      title: 'No emails awaiting retry',
      description: 'Transient delivery failures scheduled for automatic retry appear here.',
    },
  },
  {
    id: 'sent',
    label: 'Sent',
    empty: {
      icon: MailCheck,
      title: 'No sent emails',
      description: 'Emails successfully handed off to the transport appear here.',
    },
  },
  {
    id: 'failed',
    label: 'Failed',
    empty: {
      icon: MailX,
      title: 'No failed emails',
      description: 'Emails that hit permanent errors or exhausted retries appear here.',
    },
  },
  {
    id: 'cancelled',
    label: 'Cancelled',
    empty: {
      icon: Ban,
      title: 'No cancelled emails',
      description: 'Queued or retrying emails cancelled by an administrator appear here.',
    },
  },
]

export const PAGE_SIZE_OPTIONS = [
  { id: '20', label: '20 per page' },
  { id: '50', label: '50 per page' },
  { id: '100', label: '100 per page' },
]

export function canRetryEmail(status: EmailDeliveryStatus): boolean {
  return status === 'failed' || status === 'cancelled'
}

export function canCancelEmail(status: EmailDeliveryStatus): boolean {
  return status === 'queued' || status === 'retrying'
}

export function totalEmailCount(counts: EmailStatusCounts): number {
  return (
    counts.queued +
    counts.sending +
    counts.retrying +
    counts.sent +
    counts.failed +
    counts.cancelled
  )
}

export function formatRecipient(recipient: EmailRecipient): string {
  return recipient.displayName ? `${recipient.displayName} <${recipient.email}>` : recipient.email
}

export function formatRecipientList(recipients: EmailRecipient[]): string {
  return recipients.length > 0 ? recipients.map(formatRecipient).join(', ') : '—'
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}
