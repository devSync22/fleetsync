export type EmailDeliveryStatus =
  | 'queued'
  | 'sending'
  | 'retrying'
  | 'sent'
  | 'failed'
  | 'cancelled'

export type EmailStatusFilter = 'all' | EmailDeliveryStatus

export interface EmailRecipient {
  email: string
  displayName: string | null
}

export interface EmailLogSummary {
  id: string
  sourceModule: string
  correlationType: string | null
  correlationId: string | null
  subject: string
  to: EmailRecipient[]
  ccCount: number
  bccCount: number
  attachmentCount: number
  status: EmailDeliveryStatus
  attemptCount: number
  maxAttempts: number
  nextRetryAt: string | null
  sentAt: string | null
  lastErrorCode: string | null
  createdAt: string
}

export type EmailStatusCounts = Record<EmailDeliveryStatus, number>

export interface EmailLogPage {
  items: EmailLogSummary[]
  page: number
  pageSize: number
  totalCount: number
  statusCounts: EmailStatusCounts
}

export interface EmailAttachment {
  id: string
  fileName: string
  contentType: string
  sizeBytes: number
  sha256Checksum: string | null
  documentId: string | null
}

export interface EmailLogDetail {
  id: string
  fromAddress: string
  fromName: string | null
  replyToAddress: string | null
  to: EmailRecipient[]
  cc: EmailRecipient[]
  bcc: EmailRecipient[]
  subject: string
  textBody: string | null
  htmlBody: string | null
  templateKey: string | null
  isBodyRedacted: boolean
  sourceModule: string
  correlationType: string | null
  correlationId: string | null
  requestedByUserId: string | null
  status: EmailDeliveryStatus
  attemptCount: number
  maxAttempts: number
  nextRetryAt: string | null
  lastAttemptAt: string | null
  sentAt: string | null
  providerMessageId: string | null
  lastErrorCode: string | null
  lastErrorMessage: string | null
  attachments: EmailAttachment[]
  createdAt: string
  updatedAt: string
}

export interface EmailSendResult {
  emailLogId: string
  status: EmailDeliveryStatus
  deduplicated: boolean
}

export interface EmailLogListQuery {
  status?: EmailDeliveryStatus
  sourceModule?: string
  recipient?: string
  correlationType?: string
  correlationId?: string
  from?: string
  to?: string
  page?: number
  pageSize?: number
}

export interface SendTestEmailRequest {
  to: string
  subject?: string | null
  body?: string | null
}
