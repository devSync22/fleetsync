import { vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import type { AxiosRequestConfig } from 'axios'
import type { ApiUser } from '../services/adminUsersApi'

/** Two accounts as GET /auth/users returns them. */
export const kasun: ApiUser = {
  id: '11111111-0000-4000-8000-000000000142',
  fullName: 'Kasun Perera',
  email: 'kasun@fms.lk',
  phoneNumber: '+94771234567',
  role: 'driver',
  isActive: true,
  createdAt: '2026-03-02T04:00:00Z',
  lastSignInAt: null,
}

export const nadeesha: ApiUser = {
  ...kasun,
  id: '22222222-0000-4000-8000-000000000034',
  fullName: 'Nadeesha Fernando',
  email: 'nadeesha@lankatiles.lk',
  role: 'customer',
  isActive: false,
}

/**
 * Stubs the user and audit endpoints. `users` is the directory; GET /auth/users?role=… counts
 * active accounts of that role; the audit log returns one sign-in per user.
 */
export function stubUserApi(users: ApiUser[] = [kasun, nadeesha]) {
  const get = vi.spyOn(apiClient, 'get').mockImplementation(async (url: string, config?: AxiosRequestConfig) => {
    const params = (config?.params ?? {}) as Record<string, unknown>
    if (url === '/auth/audit-log') {
      return {
        data: {
          items: [{ id: 'e1', occurredAt: '2026-12-01T03:00:00Z', action: 'LOGIN', succeeded: true, userId: params.userId, userFullName: null }],
          page: 1,
          pageSize: 8,
          totalCount: 1,
        },
      }
    }
    if (url.startsWith('/auth/users/')) return { data: users.find((u) => url.endsWith(u.id)) }
    const rows = users.filter(
      (u) => (params.role === undefined || u.role === params.role) && (params.isActive === undefined || u.isActive === params.isActive),
    )
    return { data: { items: rows, page: 1, pageSize: params.pageSize ?? 8, totalCount: rows.length } }
  })
  const put = vi.spyOn(apiClient, 'put').mockResolvedValue({ data: {} })
  return { get, put }
}
