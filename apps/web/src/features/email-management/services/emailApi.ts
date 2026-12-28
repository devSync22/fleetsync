import { apiClient } from '@/services/apiClient'
import type {
  EmailLogDetail,
  EmailLogListQuery,
  EmailLogPage,
  EmailSendResult,
  SendTestEmailRequest,
} from '../types'

function buildListParams(query: EmailLogListQuery): Record<string, string | number> {
  const params: Record<string, string | number> = {}

  if (query.status) params.status = query.status
  if (query.sourceModule?.trim()) params.sourceModule = query.sourceModule.trim()
  if (query.recipient?.trim()) params.recipient = query.recipient.trim()
  if (query.correlationType?.trim()) params.correlationType = query.correlationType.trim()
  if (query.correlationId?.trim()) params.correlationId = query.correlationId.trim()
  if (query.from?.trim()) params.from = query.from.trim()
  if (query.to?.trim()) params.to = query.to.trim()
  if (query.page !== undefined) params.page = query.page
  if (query.pageSize !== undefined) params.pageSize = query.pageSize

  return params
}

/** Lists paginated email delivery logs matching the optional filters. */
export async function listEmailLogs(query: EmailLogListQuery = {}): Promise<EmailLogPage> {
  const { data } = await apiClient.get<EmailLogPage>('/emails', {
    params: buildListParams(query),
  })
  return data
}

/** Fetches the full delivery log, attachments, and body/redaction state for one email. */
export async function getEmailLog(id: string): Promise<EmailLogDetail> {
  const { data } = await apiClient.get<EmailLogDetail>(`/emails/${encodeURIComponent(id)}`)
  return data
}

/** Queues a diagnostic test email to verify transport configuration. */
export async function sendTestEmail(request: SendTestEmailRequest): Promise<EmailSendResult> {
  const payload: SendTestEmailRequest = {
    to: request.to.trim(),
    ...(request.subject?.trim() ? { subject: request.subject.trim() } : {}),
    ...(request.body?.trim() ? { body: request.body.trim() } : {}),
  }
  const { data } = await apiClient.post<EmailSendResult>('/emails/test', payload)
  return data
}

/** Re-queues a failed or cancelled email for another delivery attempt. */
export async function retryEmail(id: string): Promise<EmailLogDetail> {
  const { data } = await apiClient.post<EmailLogDetail>(`/emails/${encodeURIComponent(id)}/retry`)
  return data
}

/** Cancels a queued or retrying email before dispatch. */
export async function cancelEmail(id: string): Promise<void> {
  await apiClient.post(`/emails/${encodeURIComponent(id)}/cancel`)
}
