import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { renderRoute } from '@/test/renderRoute'
import type { ApiAuditEntry } from '../services/auditLogApi'
import { AuditLogPage } from './AuditLogPage'

const SUBJECT_ID = '7d1e0c2a-0000-4000-8000-000000000118'

/** An admin deactivating an account, as GET /auth/audit-log returns it. */
const deactivation: ApiAuditEntry = {
  id: 'a0000000-0000-4000-8000-000000000001',
  occurredAt: new Date().toISOString(),
  action: 'ACCOUNT_DEACTIVATED',
  category: 'accounts',
  succeeded: true,
  entityType: 'User',
  entityId: SUBJECT_ID,
  userId: 'u-admin',
  userFullName: 'Ayesha Silva',
  userEmail: 'ayesha@fms.lk',
  userRole: 'fleet-administrator',
  subjectUserId: SUBJECT_ID,
  subjectName: 'Kasun Perera',
  details: null,
  ipAddress: '10.0.0.4',
}

const failedSignIn: ApiAuditEntry = {
  ...deactivation,
  id: 'a0000000-0000-4000-8000-000000000002',
  action: 'LOGIN_FAILED',
  category: 'sign-in',
  succeeded: false,
  entityId: 'someone@example.lk',
  userId: null,
  userFullName: null,
  userEmail: null,
  userRole: null,
  subjectUserId: null,
  subjectName: null,
}

/** Stubs the list, one event by id and the user list. */
function stubApi() {
  return vi.spyOn(apiClient, 'get').mockImplementation(async (url: string) => {
    if (url === '/auth/users') return { data: { items: [{ id: 'u-admin', fullName: 'Ayesha Silva' }], page: 1, pageSize: 100, totalCount: 1 } }
    if (url.startsWith('/auth/audit-log/')) {
      const id = url.split('/').at(-1)
      return { data: [deactivation, failedSignIn].find((e) => e.id === id) }
    }
    return { data: { items: [deactivation, failedSignIn], page: 1, pageSize: 10, totalCount: 2 } }
  })
}

beforeEach(() => {
  stubApi()
})
afterEach(() => vi.restoreAllMocks())

describe('AuditLogPage', () => {
  it('shows events with readable actions, names and results', async () => {
    renderRoute(<AuditLogPage />, { path: '/admin/audit-log' })

    expect(await screen.findByText('Deactivated an account')).toBeInTheDocument()
    expect(screen.getAllByText('Ayesha Silva').length).toBeGreaterThan(0)
    // A failed sign-in with an unknown email has nobody signed in.
    expect(screen.getByText('Sign-in failed')).toBeInTheDocument()
    expect(screen.getByText('System')).toBeInTheDocument()
    expect(screen.getAllByText('Failed').length).toBeGreaterThan(0)
  })

  it('sends the filters to the API', async () => {
    const get = vi.mocked(apiClient.get)
    renderRoute(<AuditLogPage />, { path: '/admin/audit-log', url: '/admin/audit-log?module=sign-in&result=failed&period=7d' })

    await screen.findByText('Sign-in failed')
    const call = get.mock.calls.find(([url]) => url === '/auth/audit-log')
    expect(call?.[1]?.params).toMatchObject({ category: 'sign-in', result: 'failed', page: 1, pageSize: 10 })
  })
})

describe('AuditLogPage as the owner’s Audit trail', () => {
  it('is read-only: no export, even when ?export=1 is in the URL', async () => {
    renderRoute(<AuditLogPage role="owner" />, { path: '/owner/audit-trail', url: '/owner/audit-trail?export=1' })
    expect(screen.getByRole('heading', { name: 'Audit trail' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Export report' })).not.toBeInTheDocument()
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getAllByText('Read only').length).toBeGreaterThan(0)
  })

  it('links "View user" to the owner’s User profiles', async () => {
    const user = renderRoute(<AuditLogPage role="owner" />, { path: '/owner/audit-trail' })
    await user.click(await screen.findByText('Deactivated an account'))
    const panel = screen.getByRole('region', { name: 'Event details' })
    const link = await within(panel).findByRole('link', { name: 'View user' })
    expect(link).toHaveAttribute('href', `/owner/users?user=${SUBJECT_ID}`)
  })

  it('keeps Export for the administrator', async () => {
    renderRoute(<AuditLogPage />, { path: '/admin/audit-log' })
    expect(screen.getByRole('heading', { name: 'Audit log' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Export report' })).toBeInTheDocument()
  })
})
