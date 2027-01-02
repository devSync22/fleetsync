import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { renderRoute } from '@/test/renderRoute'
import { kasun, stubUserApi } from './userApiStub'
import { UserAccountsPage } from './UserAccountsPage'

const renderPage = (url = '/admin/users') => renderRoute(<UserAccountsPage />, { path: '/admin/users', url })

afterEach(() => vi.restoreAllMocks())

describe('UserAccountsPage', () => {
  it('lists users from the API with their role and status', async () => {
    const { get } = stubUserApi()
    renderPage('/admin/users?role=driver&status=active')

    const row = (await screen.findByText('Kasun Perera')).closest('tr')!
    expect(within(row).getByText('Driver')).toBeInTheDocument()
    expect(within(row).getByText('Active')).toBeInTheDocument()
    expect(get).toHaveBeenCalledWith('/auth/users', { params: { search: undefined, role: 'driver', isActive: true, page: 1, pageSize: 8 } })
  })

  it('shows the four tabs and Create user', async () => {
    stubUserApi()
    renderPage()

    expect(await screen.findByRole('tab', { name: /Drivers/ })).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: /Customer companies/ })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Create user/ })).toHaveAttribute('href', '/admin/users/new')
  })

  it('changes a staff role through the API with a reason', async () => {
    const { put } = stubUserApi()
    put.mockResolvedValueOnce({ data: { ...kasun, role: 'mechanic' } })
    const user = renderPage()

    const row = (await screen.findByText('Kasun Perera')).closest('tr')!
    await user.click(within(row).getByRole('button', { name: 'More actions for Kasun Perera' }))
    await user.click(await screen.findByText('Change role'))
    const dialog = await screen.findByRole('dialog', { name: /Change role/ })
    await user.click(within(dialog).getByRole('radio', { name: /Mechanic/ }))
    await user.type(within(dialog).getByLabelText('Reason for change'), 'Moved to the workshop')
    await user.click(within(dialog).getByRole('button', { name: 'Change role' }))

    expect(put).toHaveBeenCalledWith(`/auth/users/${kasun.id}/role`, {
      role: 'mechanic',
      reason: 'Moved to the workshop',
      licenceNumber: undefined,
      licenceClass: undefined,
      licenceExpiry: undefined,
    })
    expect(await screen.findByText(/Kasun Perera now has the Mechanic role/)).toBeInTheDocument()
  })

  it('lists drivers with their licence status on the Drivers tab', async () => {
    const { get } = stubUserApi()
    get.mockImplementation(async (url: string) => {
      if (url === '/auth/drivers') {
        const driver = {
          userId: kasun.id,
          fullName: 'Kasun Perera',
          email: kasun.email,
          phoneNumber: kasun.phoneNumber,
          isActive: true,
          licenceNumber: 'B1234567',
          licenceClass: 'heavy',
          licenceExpiry: '2026-12-30',
          licenceStatus: 'expiring',
          expiresInDays: 5,
        }
        return { data: { items: [driver], page: 1, pageSize: 8, totalCount: 1, attention: [driver] } }
      }
      return { data: { items: [], page: 1, pageSize: 8, totalCount: 0 } }
    })
    renderPage('/admin/users?tab=drivers')

    const row = (await screen.findByText('B1234567')).closest('tr')!
    expect(within(row).getByText('Expires in 5 days')).toBeInTheDocument()
    expect(within(row).getByText(/Heavy vehicle/)).toBeInTheDocument()
    expect(screen.getByText(/1 driver licence needs attention/)).toBeInTheDocument()
  })

  it('deactivates an account through the API', async () => {
    const { put } = stubUserApi()
    const user = renderPage()

    const row = (await screen.findByText('Kasun Perera')).closest('tr')!
    await user.click(within(row).getByRole('button', { name: 'More actions for Kasun Perera' }))
    await user.click(await screen.findByText('Deactivate account'))
    const dialog = await screen.findByRole('dialog', { name: /Deactivate Kasun Perera/ })
    await user.click(within(dialog).getByRole('button', { name: /Deactivate/ }))

    expect(put).toHaveBeenCalledWith(`/auth/users/${kasun.id}/status`, { isActive: false })
    expect(await screen.findByText(/Kasun Perera’s account was deactivated/)).toBeInTheDocument()
  })

  it('shows recent activity from the audit log on the profile', async () => {
    stubUserApi()
    renderPage(`/admin/users?user=${kasun.id}`)

    const sheet = await screen.findByRole('dialog', { name: 'User profile' })
    expect(await within(sheet).findByRole('heading', { name: 'Kasun Perera' })).toBeInTheDocument()
    expect(within(sheet).getAllByText('Login').length).toBeGreaterThan(0)
    expect(within(sheet).getByRole('button', { name: 'Deactivate' })).toBeInTheDocument()
  })
})
