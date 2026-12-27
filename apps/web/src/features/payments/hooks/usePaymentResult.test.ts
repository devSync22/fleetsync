import { act, renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import { getPaymentResult } from '../services/paymentsApi'
import type { PaymentResult } from '../types'
import { MAX_POLLS, POLL_MS, usePaymentResult } from './usePaymentResult'

vi.mock('../services/paymentsApi', () => ({ getPaymentResult: vi.fn() }))

const fetchResult = vi.mocked(getPaymentResult)

const result = (status: PaymentResult['status']): PaymentResult => ({
  paymentId: 'PAY-2026-000123',
  orderId: 'ORD-1103',
  status,
  amount: 27660,
  cardLast4: status === 'success' ? '1292' : null,
  reference: null,
  dateLabel: '23 Dec 2026, 10:01',
  failureReason: null,
  validUntilLabel: '24 Dec, 18:00',
  invoiceId: null,
})

/** Lets pending promises settle, then moves the clock on by one poll. */
async function nextPoll() {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(POLL_MS)
  })
}

beforeEach(() => {
  vi.useFakeTimers()
  fetchResult.mockReset()
})

afterEach(() => {
  vi.useRealTimers()
})

describe('usePaymentResult', () => {
  it('keeps asking while pending and stops at the outcome', async () => {
    fetchResult.mockResolvedValueOnce(result('pending')).mockResolvedValueOnce(result('pending')).mockResolvedValue(result('success'))
    const { result: hook } = renderHook(() => usePaymentResult('PAY-2026-000123'))

    await act(async () => {
      await vi.advanceTimersByTimeAsync(0)
    })
    expect(hook.current.state).toMatchObject({ status: 'success', data: { status: 'pending' } })

    await nextPoll()
    await nextPoll()
    expect(hook.current.state).toMatchObject({ status: 'success', data: { status: 'success' } })

    const calls = fetchResult.mock.calls.length
    await nextPoll()
    expect(fetchResult.mock.calls.length).toBe(calls)
  })

  it('gives up after the time limit, says it is still processing, and can check again', async () => {
    fetchResult.mockResolvedValue(result('pending'))
    const { result: hook } = renderHook(() => usePaymentResult('PAY-2026-000123'))
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0)
    })

    for (let i = 0; i < MAX_POLLS; i++) await nextPoll()
    expect(hook.current.stillProcessing).toBe(true)
    const calls = fetchResult.mock.calls.length
    await nextPoll()
    expect(fetchResult.mock.calls.length).toBe(calls)

    fetchResult.mockResolvedValue(result('failed'))
    act(() => hook.current.checkAgain())
    expect(hook.current.stillProcessing).toBe(false)
    await nextPoll()
    expect(hook.current.state).toMatchObject({ status: 'success', data: { status: 'failed' } })
  })

  it('doesn’t poll at all when the first answer is already final', async () => {
    fetchResult.mockResolvedValue(result('success'))
    const { result: hook } = renderHook(() => usePaymentResult('PAY-2026-000123'))
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0)
    })

    await nextPoll()
    await nextPoll()

    expect(fetchResult).toHaveBeenCalledOnce()
    expect(hook.current).toMatchObject({ stillProcessing: false, state: { status: 'success', data: { status: 'success' } } })
  })

  it('counts a failed poll and tries again', async () => {
    fetchResult
      .mockResolvedValueOnce(result('pending'))
      .mockRejectedValueOnce(new ApiError('Network down'))
      .mockResolvedValue(result('success'))
    const { result: hook } = renderHook(() => usePaymentResult('PAY-2026-000123'))
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0)
    })

    await nextPoll()
    expect(hook.current.state).toMatchObject({ data: { status: 'pending' } })
    await nextPoll()
    expect(hook.current.state).toMatchObject({ data: { status: 'success' } })
  })
})
