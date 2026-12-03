import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import type { ApiApplicationDetails } from '../services/applicationsApi'
import { ApplicationReviewPage } from './ApplicationReviewPage'

const ID = '0b6f8a52-3c1d-4e8f-9a7b-2d4c6e8f0a1b'

/** A pending driver application as GET /auth/applications/{id} returns it. */
function driverApplication(overrides: Partial<ApiApplicationDetails> = {}): ApiApplicationDetails {
  return {
    id: ID,
    reference: 'REG-2026-00118',
    applicationFormCode: null,
    role: 'driver',
    fullName: 'Tharindu Wijesinghe',
    nic: '199512345678',
    email: 'tharindu.w@example.lk',
    emailVerified: true,
    mobile: '0771234567',
    licenceNumber: 'B3344556',
    licenceClass: 'heavy',
    licenceExpiry: '2030-05-31',
    companyName: null,
    businessRegistrationNo: null,
    billingAddress: null,
    status: 'pending',
    submittedAt: '2026-11-28T04:42:00Z',
    reviewedAt: null,
    reviewedByName: null,
    rejectionReason: null,
    activatedAt: null,
    userId: null,
    documents: [{ id: 'd1', fileName: 'nic-copy.pdf', contentType: 'application/pdf', sizeBytes: 1_258_291 }],
    ...overrides,
  }
}

/** Stubs the API: GET returns `application`; approve / reject return `afterDecision`. */
function stubApi(application: ApiApplicationDetails, afterDecision?: ApiApplicationDetails) {
  const get = vi.spyOn(apiClient, 'get').mockResolvedValue({ data: application })
  const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: afterDecision ?? application })
  return { get, post }
}

function renderReview() {
  render(
    <MemoryRouter initialEntries={[`/admin/applications/${ID}`]}>
      <Routes>
        <Route path="/admin/applications/:applicationId" element={<ApplicationReviewPage />} />
      </Routes>
    </MemoryRouter>,
  )
}

afterEach(() => vi.restoreAllMocks())

describe('ApplicationReviewPage', () => {
  it('shows the applicant, licence and documents from the API', async () => {
    const { get } = stubApi(driverApplication())
    renderReview()

    await screen.findByRole('heading', { name: 'Tharindu Wijesinghe' })
    expect(get).toHaveBeenCalledWith(`/auth/applications/${ID}`)
    expect(screen.getByText('B3344556')).toBeInTheDocument()
    expect(screen.getByText('Heavy vehicle')).toBeInTheDocument()
    expect(screen.getByText('nic-copy.pdf')).toBeInTheDocument()
    expect(screen.getByText('PDF · 1.2 MB')).toBeInTheDocument()
  })

  it('approves a staff application and says an activation link was sent', async () => {
    const user = userEvent.setup()
    const { post } = stubApi(
      driverApplication(),
      driverApplication({ status: 'approved', reviewedAt: '2026-12-03T05:00:00Z', reviewedByName: 'Ayesha Silva' }),
    )
    renderReview()

    await user.click(await screen.findByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve application' })
    await user.click(within(dialog).getByRole('button', { name: 'Approve' }))

    expect(post).toHaveBeenCalledWith(`/auth/applications/${ID}/approve`)
    expect(await screen.findByText('Application approved')).toBeInTheDocument()
    expect(screen.getByText(/was emailed a link to set their password/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()
  })

  it('won’t approve a customer who hasn’t verified their email', async () => {
    const user = userEvent.setup()
    stubApi(
      driverApplication({
        role: 'customer',
        fullName: 'Nadeesha Fernando',
        emailVerified: false,
        companyName: 'Lanka Tiles PLC',
        businessRegistrationNo: 'PV 00123456',
        billingAddress: '12 Galle Road, Colombo 03',
        nic: null,
        licenceNumber: null,
        licenceClass: null,
        licenceExpiry: null,
        documents: [],
      }),
    )
    renderReview()

    expect(await screen.findByText('Lanka Tiles PLC')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve application' })
    expect(within(dialog).getByText('Email not verified yet')).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: 'Approve' })).toBeDisabled()
  })

  it('rejects with the edited message as the reason', async () => {
    const user = userEvent.setup()
    const { post } = stubApi(
      driverApplication(),
      driverApplication({ status: 'rejected', reviewedAt: '2026-12-03T05:00:00Z', reviewedByName: 'Ayesha Silva', rejectionReason: 'x' }),
    )
    renderReview()

    await user.click(await screen.findByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('dialog', { name: 'Reject application' })
    const message = within(dialog).getByLabelText('Message to applicant')
    await user.clear(message)
    await user.type(message, 'Please attach a clearer NIC copy.')
    await user.click(within(dialog).getByRole('button', { name: 'Reject application' }))

    expect(post).toHaveBeenCalledWith(`/auth/applications/${ID}/reject`, { reason: 'Please attach a clearer NIC copy.' })
    expect(await screen.findByText('Application rejected')).toBeInTheDocument()
  })

  it('shows the outcome of an application that is already decided', async () => {
    stubApi(
      driverApplication({
        status: 'rejected',
        reviewedAt: '2026-11-29T08:30:00Z',
        reviewedByName: 'Ayesha Silva',
        rejectionReason: 'Your licence has expired.',
      }),
    )
    renderReview()

    await screen.findByRole('heading', { name: 'Tharindu Wijesinghe' })
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Reject' })).not.toBeInTheDocument()
    expect(screen.getByText(/Rejected by Ayesha Silva .*: Your licence has expired\./)).toBeInTheDocument()
  })
})
