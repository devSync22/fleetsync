import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, apiClient } from '@/services/apiClient'
import { cancelEmail, getEmailLog, listEmailLogs, retryEmail, sendTestEmail } from './emailApi'
import type { EmailLogDetail, EmailLogPage, EmailSendResult } from '../types'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn(), post: vi.fn() } }
})

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

const samplePage: EmailLogPage = {
  items: [
    {
      id: '11111111-1111-1111-1111-111111111111',
      sourceModule: 'auth',
      correlationType: 'PasswordReset',
      correlationId: 'usr-42',
      subject: 'Reset your FleetSync password',
      to: [{ email: 'kasun@fleetsync.lk', displayName: 'Kasun Perera' }],
      ccCount: 0,
      bccCount: 0,
      attachmentCount: 0,
      status: 'sent',
      attemptCount: 1,
      maxAttempts: 5,
      nextRetryAt: null,
      sentAt: '2026-12-24T10:15:00Z',
      lastErrorCode: null,
      createdAt: '2026-12-24T10:14:55Z',
    },
  ],
  page: 1,
  pageSize: 20,
  totalCount: 1,
  statusCounts: {
    queued: 0,
    sending: 0,
    retrying: 0,
    sent: 1,
    failed: 0,
    cancelled: 0,
  },
}

const sampleDetail: EmailLogDetail = {
  id: '22222222-2222-2222-2222-222222222222',
  fromAddress: 'noreply@fleetsync.lk',
  fromName: 'FleetSync',
  replyToAddress: 'support@fleetsync.lk',
  to: [{ email: 'driver@fleetsync.lk', displayName: null }],
  cc: [],
  bcc: [],
  subject: 'Trip assignment notice',
  textBody: 'You have been assigned to TRP-204.',
  htmlBody: '<p>You have been assigned to TRP-204.</p>',
  templateKey: 'trip-assigned',
  isBodyRedacted: false,
  sourceModule: 'trips',
  correlationType: 'Trip',
  correlationId: 'TRP-204',
  requestedByUserId: 'coord-1',
  status: 'failed',
  attemptCount: 5,
  maxAttempts: 5,
  nextRetryAt: null,
  lastAttemptAt: '2026-12-24T09:30:00Z',
  sentAt: null,
  providerMessageId: null,
  lastErrorCode: 'smtp.auth_failed',
  lastErrorMessage: 'SMTP authentication failed.',
  attachments: [],
  createdAt: '2026-12-24T09:00:00Z',
  updatedAt: '2026-12-24T09:30:00Z',
}

beforeEach(() => {
  vi.resetAllMocks()
})

describe('emailApi', () => {
  it('lists email logs with empty params by default', async () => {
    get.mockResolvedValueOnce({ data: samplePage })

    const result = await listEmailLogs()

    expect(get).toHaveBeenCalledWith('/emails', { params: {} })
    expect(result).toEqual(samplePage)
  })

  it('serializes active filters and trims whitespace when listing logs', async () => {
    get.mockResolvedValueOnce({ data: samplePage })

    await listEmailLogs({
      status: 'retrying',
      sourceModule: '  notifications  ',
      recipient: '  kasun@fleetsync.lk ',
      correlationType: 'Order',
      correlationId: 'ORD-101',
      from: '2026-12-01T00:00:00Z',
      to: '2026-12-24T23:59:59Z',
      page: 2,
      pageSize: 50,
    })

    expect(get).toHaveBeenCalledWith('/emails', {
      params: {
        status: 'retrying',
        sourceModule: 'notifications',
        recipient: 'kasun@fleetsync.lk',
        correlationType: 'Order',
        correlationId: 'ORD-101',
        from: '2026-12-01T00:00:00Z',
        to: '2026-12-24T23:59:59Z',
        page: 2,
        pageSize: 50,
      },
    })
  })

  it('omits blank string filters from query params', async () => {
    get.mockResolvedValueOnce({ data: samplePage })

    await listEmailLogs({
      sourceModule: '   ',
      recipient: '',
      page: 1,
    })

    expect(get).toHaveBeenCalledWith('/emails', {
      params: { page: 1 },
    })
  })

  it('fetches single email log detail by id', async () => {
    get.mockResolvedValueOnce({ data: sampleDetail })

    const result = await getEmailLog('22222222-2222-2222-2222-222222222222')

    expect(get).toHaveBeenCalledWith('/emails/22222222-2222-2222-2222-222222222222')
    expect(result).toEqual(sampleDetail)
  })

  it('sends test email with trimmed recipient and optional subject and body', async () => {
    const response: EmailSendResult = {
      emailLogId: '33333333-3333-3333-3333-333333333333',
      status: 'queued',
      deduplicated: false,
    }
    post.mockResolvedValueOnce({ data: response })

    const result = await sendTestEmail({
      to: '  admin@fleetsync.lk  ',
      subject: '  SMTP smoke test ',
      body: '   ',
    })

    expect(post).toHaveBeenCalledWith('/emails/test', {
      to: 'admin@fleetsync.lk',
      subject: 'SMTP smoke test',
    })
    expect(result).toEqual(response)
  })

  it('retries an email log via POST /emails/{id}/retry', async () => {
    const requeued: EmailLogDetail = { ...sampleDetail, status: 'queued', nextRetryAt: null }
    post.mockResolvedValueOnce({ data: requeued })

    const result = await retryEmail(sampleDetail.id)

    expect(post).toHaveBeenCalledWith(`/emails/${sampleDetail.id}/retry`)
    expect(result.status).toBe('queued')
  })

  it('cancels an email log via POST /emails/{id}/cancel', async () => {
    post.mockResolvedValueOnce({ data: undefined })

    await cancelEmail(sampleDetail.id)

    expect(post).toHaveBeenCalledWith(`/emails/${sampleDetail.id}/cancel`)
  })

  it('propagates ApiError rejections from the API client', async () => {
    const apiError = new ApiError('Only failed or cancelled emails can be retried.', 409, {
      errorCode: 'email.cannot_retry',
      title: 'Email cannot be retried',
      detail: 'Only failed or cancelled emails can be retried.',
    })
    post.mockRejectedValueOnce(apiError)

    await expect(retryEmail(sampleDetail.id)).rejects.toBe(apiError)
  })
})
