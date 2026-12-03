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

  it('hides the screens the API can’t serve yet', async () => {
    stubUserApi()
    const user = renderPage()
    expect(screen.queryByRole('tab', { name: /Drivers/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /Create user/ })).not.toBeInTheDocument()

    const row = (await screen.findByText('Kasun Perera')).closest('tr')!
    await user.click(within(row).getByRole('button', { name: 'More actions for Kasun Perera' }))
    expect(screen.queryByText('Change role')).not.toBeInTheDocument()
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
