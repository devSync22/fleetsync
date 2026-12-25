import { describe, expect, it } from 'vitest'
import { toAdminDashboard } from './adminDashboardApi'

describe('toAdminDashboard', () => {
  it('maps counts, labels and the capped lists from GET /auth/admin-dashboard', () => {
    const dashboard = toAdminDashboard({
      activeUsers: 40,
      deactivatedUsers: 2,
      usersByRole: [
        { role: 'driver', total: 12, active: 11 },
        { role: 'customer', total: 20, active: 19 },
      ],
      pendingApplicationCount: 7,
      oldestPendingApplicationAt: new Date(Date.now() - 3 * 86_400_000).toISOString(),
      pendingApplications: [
        { id: 'a1', reference: 'REG-2026-0001', fullName: 'Ruwan Bandara', email: 'ruwan@example.com', role: 'coordinator', submittedAt: new Date().toISOString() },
      ],
      pendingChangeRequestCount: 1,
      pendingChangeRequests: [{ id: 'c1', userId: 'u1', fullName: 'Kasun Perera', role: 'driver', field: 'phone', requestedAt: new Date().toISOString() }],
      auditEventsToday: 12,
      lastAuditEventAt: new Date().toISOString(),
      recentAudit: [
        {
          id: 'e1',
          occurredAt: new Date().toISOString(),
          action: 'ROLE_CHANGED',
          succeeded: true,
          entityType: 'User',
          entityId: 'u1',
          userFullName: 'Ayesha Perera',
          userRole: 'fleet-administrator',
          subjectName: 'Kasun Perera',
        },
      ],
    })

    expect(dashboard.pendingApplicationCount).toBe(7)
    expect(dashboard.oldestApplicationWait).toBe('3 days')
    expect(dashboard.pendingApplications[0]).toMatchObject({ applicationId: 'a1', type: 'Staff', requestedRole: 'Coordinator' })
    expect(dashboard.changeRequests[0]).toEqual({ requestId: 'c1', who: 'Kasun Perera · Driver', field: 'Mobile number' })
    expect(dashboard.usersByRole.find((r) => r.label === 'Drivers')?.count).toBe(11)
    expect(dashboard.usersByRole.find((r) => r.label === 'Mechanics')?.count).toBe(0)
    expect(dashboard.recentAudit[0]).toMatchObject({ action: 'Changed a user role', record: 'Kasun Perera', result: 'success' })
  })
})
