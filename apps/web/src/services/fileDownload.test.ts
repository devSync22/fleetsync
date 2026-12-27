import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from './apiClient'
import { downloadFile, fromBlobError } from './fileDownload'

vi.mock('./apiClient', async (importOriginal) => ({
  ...(await importOriginal<typeof import('./apiClient')>()),
  apiClient: { get: vi.fn() },
}))

const get = vi.mocked(apiClient.get)

/** An error as apiClient throws it for a blob request: the ProblemDetails are still a Blob. */
const blobError = (status: number, body: string) =>
  new ApiError('Request failed', status, new Blob([body], { type: 'application/problem+json' }) as never)

let click: ReturnType<typeof vi.spyOn>
let saved: { href: string; download: string }[]

beforeEach(() => {
  vi.clearAllMocks()
  saved = []
  URL.createObjectURL = vi.fn(() => 'blob:invoice')
  URL.revokeObjectURL = vi.fn()
  click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    saved.push({ href: this.href, download: this.download })
  })
})

afterEach(() => {
  click.mockRestore()
})

describe('downloadFile', () => {
  it('asks for a blob through apiClient and saves it under the given name', async () => {
    const pdf = new Blob(['%PDF-1.7'], { type: 'application/pdf' })
    get.mockResolvedValue({ data: pdf })

    await downloadFile('/customer/invoices/INV-2026-000001/pdf', 'Invoice_INV-2026-000001.pdf')

    expect(get).toHaveBeenCalledWith('/customer/invoices/INV-2026-000001/pdf', { responseType: 'blob' })
    expect(URL.createObjectURL).toHaveBeenCalledWith(pdf)
    expect(saved).toEqual([{ href: 'blob:invoice', download: 'Invoice_INV-2026-000001.pdf' }])
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:invoice')
  })

  it('reads the ProblemDetails out of a blob error', async () => {
    get.mockRejectedValue(blobError(404, JSON.stringify({ errorCode: 'payments.invoice_not_found', detail: 'Invoice INV-1 was not found.' })))

    const error = await downloadFile('/x', 'x.pdf').catch((caught: unknown) => caught)

    expect(error).toBeInstanceOf(ApiError)
    expect(error).toMatchObject({ status: 404, errorCode: 'payments.invoice_not_found', message: 'Invoice INV-1 was not found.' })
    expect(saved).toEqual([])
  })
})

describe('fromBlobError', () => {
  it('keeps an error that has no blob body', async () => {
    const network = new ApiError('Check your internet connection and try again.', 0)

    expect(await fromBlobError(network)).toBe(network)
  })

  it('gives a plain message when the body isn’t JSON', async () => {
    expect(await fromBlobError(blobError(502, '<html>Bad gateway</html>'))).toMatchObject({
      status: 502,
      message: 'The file couldn’t be downloaded. Please try again.',
    })
  })
})
