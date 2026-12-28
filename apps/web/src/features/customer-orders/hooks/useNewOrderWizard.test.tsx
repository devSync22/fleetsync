import { act, renderHook, waitFor } from '@testing-library/react'
import type { ReactNode } from 'react'
import { MemoryRouter, useLocation } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import { emptyDraft } from '../newOrderOptions'
import { createOrder } from '../services/customerOrdersApi'
import type { NewOrderDraft } from '../types'
import { useNewOrderWizard } from './useNewOrderWizard'

vi.mock('../services/customerOrdersApi', () => ({ createOrder: vi.fn() }))
const createOrderMock = vi.mocked(createOrder)

// Monday 14 Sep 2026, 09:00 (local). Only Date is faked, so waitFor and the focus setTimeout still run.
const NOW = new Date(2026, 8, 14, 9, 0)

const validDraft: NewOrderDraft = {
  pickup: {
    address: 'No. 82, Sirimavo Bandaranaike Mawatha',
    city: 'Colombo 10',
    date: '2026-09-17',
    time: '08:00',
    contactName: 'Kasun Jayasinghe',
    contactPhone: '077 214 5590',
  },
  destination: {
    address: 'Lanka Tiles Showroom, Kandy Road',
    city: 'Kandy',
    deliverByDate: '',
    deliverByTime: '',
    receiverName: 'Ruwan Silva',
    receiverPhone: '071 555 0192',
  },
  cargo: {
    ...emptyDraft.cargo,
    cargoType: 'Ceramic tiles',
    packing: 'pallets',
    weightKg: '8000',
    quantity: '16',
  },
}

function wrapper({ children }: { children: ReactNode }) {
  return <MemoryRouter initialEntries={['/customer/orders/new']}>{children}</MemoryRouter>
}

function renderWizard() {
  return renderHook(() => ({ wizard: useNewOrderWizard(), location: useLocation() }), { wrapper })
}

type Wizard = ReturnType<typeof renderWizard>['result']

/** Types the whole valid draft through the setters, like the form does. */
function fillDraft(result: Wizard, draft: NewOrderDraft = validDraft) {
  act(() => {
    const w = result.current.wizard
    for (const [key, value] of Object.entries(draft.pickup)) w.setPickup(key as keyof NewOrderDraft['pickup'], value)
    for (const [key, value] of Object.entries(draft.destination))
      w.setDestination(key as keyof NewOrderDraft['destination'], value)
    for (const [key, value] of Object.entries(draft.cargo)) w.setCargo(key as keyof NewOrderDraft['cargo'], value as never)
  })
}

/** Fills the draft, passes Route and Cargo, and ticks the confirmation on Review. */
function reachReview(result: Wizard) {
  fillDraft(result)
  act(() => result.current.wizard.next())
  act(() => result.current.wizard.next())
  act(() => result.current.wizard.setConfirmed(true))
  expect(result.current.wizard.step).toBe(3)
}

function badRequest(errors: Record<string, string[]>) {
  return new ApiError('One or more validation errors occurred.', 400, {
    title: 'One or more validation errors occurred.',
    errors,
  })
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
  createOrderMock.mockReset()
})

afterEach(() => {
  vi.useRealTimers()
})

describe('useNewOrderWizard — steps and validation', () => {
  it('shows no errors until Next is pressed, then stays on Route with the step 1 errors', () => {
    const { result } = renderWizard()
    expect(result.current.wizard.errors).toEqual({})

    act(() => result.current.wizard.next())

    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.errors['pickup.address']).toBe('Enter the pickup address.')
    expect(result.current.wizard.errors['destination.receiverPhone']).toBe('Enter a phone number.')
    // Cargo errors wait for their own step.
    expect(result.current.wizard.errors['cargo.cargoType']).toBeUndefined()
  })

  it('refuses a pickup time that has already passed on the fixed clock', () => {
    const { result } = renderWizard()
    fillDraft(result, { ...validDraft, pickup: { ...validDraft.pickup, date: '2026-09-14', time: '08:30' } })

    act(() => result.current.wizard.next())

    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.errors['pickup.time']).toBe('This time has already passed. Choose a later time.')
  })

  it('moves Route → Cargo → Review on a valid draft; Back and Edit keep what was typed', () => {
    const { result } = renderWizard()
    fillDraft(result)

    act(() => result.current.wizard.next())
    expect(result.current.wizard.step).toBe(2)
    act(() => result.current.wizard.next())
    expect(result.current.wizard.step).toBe(3)

    act(() => result.current.wizard.back())
    expect(result.current.wizard.step).toBe(2)
    act(() => result.current.wizard.goTo(1))
    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.draft).toEqual(validDraft)
  })
})

describe('useNewOrderWizard — submitting', () => {
  it('asks for the confirmation before calling the API', async () => {
    const { result } = renderWizard()
    fillDraft(result)
    act(() => result.current.wizard.next())
    act(() => result.current.wizard.next())

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.confirmError).toBe(true)
    expect(createOrderMock).not.toHaveBeenCalled()

    act(() => result.current.wizard.setConfirmed(true))
    expect(result.current.wizard.confirmError).toBe(false)
  })

  it('goes back to Route when the pickup time passed while on Review', async () => {
    const { result } = renderWizard()
    fillDraft(result, { ...validDraft, pickup: { ...validDraft.pickup, date: '2026-09-14', time: '10:00' } })
    act(() => result.current.wizard.next())
    act(() => result.current.wizard.next())
    act(() => result.current.wizard.setConfirmed(true))

    vi.setSystemTime(new Date(2026, 8, 14, 10, 30))
    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.errors['pickup.time']).toBe('This time has already passed. Choose a later time.')
    expect(createOrderMock).not.toHaveBeenCalled()
  })

  it('places the order and opens its details page', async () => {
    createOrderMock.mockResolvedValue({ orderId: 'ORD-1104' })
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(createOrderMock).toHaveBeenCalledWith(validDraft)
    expect(result.current.location.pathname).toBe('/customer/orders/ORD-1104')
  })

  it('puts 400 field errors on their fields, jumps to the first one’s step and shows no banner', async () => {
    createOrderMock.mockRejectedValue(
      badRequest({ 'cargo.weightKg': ['Weight must be at most 30000 kg.'], 'cargo.unitsCount': ['Too many units.'] }),
    )
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(2)
    expect(result.current.wizard.errors['cargo.weightKg']).toBe('Weight must be at most 30000 kg.')
    expect(result.current.wizard.errors['cargo.quantity']).toBe('Too many units.')
    expect(result.current.wizard.submitError).toBeNull()
    expect(result.current.location.pathname).toBe('/customer/orders/new')
  })

  it('maps a pickup-time error from the API to the Route step', async () => {
    createOrderMock.mockRejectedValue(badRequest({ pickupAt: ['Pickup must be at least 2 hours from now.'] }))
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.errors['pickup.time']).toBe('Pickup must be at least 2 hours from now.')
  })

  it('focuses the first field with a server error', async () => {
    createOrderMock.mockRejectedValue(badRequest({ 'cargo.weightKg': ['Weight must be at most 30000 kg.'] }))
    const input = document.createElement('input')
    input.id = 'new-order-cargo-weightKg'
    document.body.append(input)
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    await waitFor(() => expect(document.activeElement).toBe(input))
    input.remove()
  })

  it('lists errors no field can show in the banner and stays on Review', async () => {
    createOrderMock.mockRejectedValue(badRequest({ 'cargo.handling[1]': ['Unknown handling flag.'] }))
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(3)
    expect(result.current.wizard.submitError?.message).toBe('Unknown handling flag.')
  })

  it('shows field errors and the leftover messages together', async () => {
    createOrderMock.mockRejectedValue(
      badRequest({ 'destination.city': ['Choose a city we serve.'], 'cargo.handling[0]': ['Unknown handling flag.'] }),
    )
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(1)
    expect(result.current.wizard.errors['destination.city']).toBe('Choose a city we serve.')
    expect(result.current.wizard.submitError?.message).toBe('Unknown handling flag.')
  })

  it('clears the server errors as soon as the customer edits the form', async () => {
    createOrderMock.mockRejectedValue(badRequest({ 'cargo.weightKg': ['Weight must be at most 30000 kg.'] }))
    const { result } = renderWizard()
    reachReview(result)
    await act(() => result.current.wizard.submitOrder())
    expect(result.current.wizard.errors['cargo.weightKg']).toBeDefined()

    act(() => result.current.wizard.setCargo('weightKg', '7500'))

    expect(result.current.wizard.errors['cargo.weightKg']).toBeUndefined()
  })

  it('keeps a non-validation error for the banner and the draft as typed', async () => {
    const serverError = new ApiError('The server is not responding. Please try again.', 503)
    createOrderMock.mockRejectedValue(serverError)
    const { result } = renderWizard()
    reachReview(result)

    await act(() => result.current.wizard.submitOrder())

    expect(result.current.wizard.step).toBe(3)
    expect(result.current.wizard.submitError).toBe(serverError)
    expect(result.current.wizard.submitting).toBe(false)
    expect(result.current.wizard.draft).toEqual(validDraft)
  })
})
