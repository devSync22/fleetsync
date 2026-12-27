import { act, renderHook } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import { useDownload } from './useDownload'

/** A download the test finishes by hand, so the "downloading" state can be seen. */
function deferred() {
  let resolve!: () => void
  let reject!: (error: unknown) => void
  const promise = new Promise<void>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}

describe('useDownload', () => {
  it('marks which key is downloading until it finishes', async () => {
    const pending = deferred()
    const run = vi.fn(() => pending.promise)
    const { result } = renderHook(() => useDownload(run))

    let done!: Promise<void>
    act(() => {
      done = result.current.download('INV-2026-000001')
    })
    expect(run).toHaveBeenCalledWith('INV-2026-000001')
    expect(result.current.downloading).toBe('INV-2026-000001')

    await act(async () => {
      pending.resolve()
      await done
    })
    expect(result.current).toMatchObject({ downloading: null, error: null })
  })

  it('keeps the ApiError a download fails with, for the page to show', async () => {
    const failure = new ApiError('We couldn’t find invoice INV-2026-000009 in your account.', 404)
    const { result } = renderHook(() => useDownload(vi.fn().mockRejectedValue(failure)))

    await act(() => result.current.download('INV-2026-000009'))

    expect(result.current.error).toBe(failure)
    expect(result.current.downloading).toBeNull()
  })

  it('turns any other failure into a general message', async () => {
    const { result } = renderHook(() => useDownload(vi.fn().mockRejectedValue(new TypeError('boom'))))

    await act(() => result.current.download('INV-2026-000001'))

    expect(result.current.error).toBeInstanceOf(ApiError)
    expect(result.current.error?.message).toBe('The download failed. Please try again.')
  })

  it('clears the last error when a new download starts', async () => {
    const run = vi.fn().mockRejectedValueOnce(new ApiError('Request failed', 500)).mockResolvedValue(undefined)
    const { result } = renderHook(() => useDownload(run))

    await act(() => result.current.download('INV-2026-000001'))
    expect(result.current.error).not.toBeNull()

    await act(() => result.current.download('INV-2026-000001'))
    expect(result.current.error).toBeNull()
  })
})
