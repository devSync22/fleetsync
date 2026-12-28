import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient, ApiError } from './apiClient'
import { downloadInvoice, invoiceDownloadError, invoiceFileName } from './invoiceDownload'

vi.mock('./apiClient', async (importOriginal) => ({
  ...(await importOriginal<typeof import('./apiClient')>()),
  apiClient: { get: vi.fn() },
}))

const get = vi.mocked(apiClient.get)

beforeEach(() => {
  vi.clearAllMocks()
  URL.createObjectURL = vi.fn(() => 'blob:invoice')
  URL.revokeObjectURL = vi.fn()
})

describe('invoiceFileName', () => {
  it('names the file after the invoice', () => {
    expect(invoiceFileName('INV-2026-000001')).toBe('Invoice_INV-2026-000001.pdf')
  })
})

describe('invoiceDownloadError', () => {
  it('words a missing invoice clearly and keeps other errors', () => {
    expect(invoiceDownloadError('INV-2026-000009', new ApiError('Request failed', 404)).message).toBe(
      'We couldn’t find invoice INV-2026-000009 in your account.',
    )
    const server = new ApiError('Something broke', 500)
    expect(invoiceDownloadError('INV-2026-000009', server)).toBe(server)
  })
})

describe('downloadInvoice', () => {
  it('downloads the PDF through apiClient and saves it as Invoice_INV-….pdf', async () => {
    const names: string[] = []
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      names.push(this.download)
    })
    get.mockResolvedValue({ data: new Blob(['%PDF'], { type: 'application/pdf' }) })

    await downloadInvoice('INV-2026-000001')

    expect(get).toHaveBeenCalledWith('/customer/invoices/INV-2026-000001/pdf', { responseType: 'blob' })
    expect(names).toEqual(['Invoice_INV-2026-000001.pdf'])
    click.mockRestore()
  })

  it('says clearly when the invoice isn’t found', async () => {
    get.mockRejectedValue(new ApiError('Request failed', 404, new Blob(['{"errorCode":"payments.invoice_not_found"}']) as never))

    await expect(downloadInvoice('INV-2026-000009')).rejects.toMatchObject({
      status: 404,
      message: 'We couldn’t find invoice INV-2026-000009 in your account.',
    })
  })

  it('keeps the connection wording when the API can’t be reached', async () => {
    get.mockRejectedValue(new ApiError('Check your internet connection and try again.', 0))

    await expect(downloadInvoice('INV-2026-000001')).rejects.toMatchObject({
      status: 0,
      message: 'Check your internet connection and try again.',
    })
  })
})
