import { afterEach, describe, expect, it, vi } from 'vitest'
import { loadPayHere, PAYHERE_SDK_URL, payWithPayHere, resetPayHereForTests, type PayHereSdk } from './payHereSdk'
import type { PayHereCheckout } from './paymentsMapping'

const payload = { sandbox: true, merchant_id: '1211149', order_id: 'PAY-2026-000123', amount: '27660.00' } as PayHereCheckout

function fakePayHere(behaviour: (sdk: PayHereSdk) => void): PayHereSdk {
  const sdk: PayHereSdk = {
    onCompleted: null,
    onDismissed: null,
    onError: null,
    startPayment: vi.fn(() => behaviour(sdk)),
  }
  return sdk
}

afterEach(() => {
  resetPayHereForTests()
  document.head.querySelectorAll('script').forEach((s) => s.remove())
})

const sdkScripts = () => [...document.head.querySelectorAll('script')].filter((s) => s.src === PAYHERE_SDK_URL)

describe('loadPayHere', () => {
  it('adds PayHere’s script once and resolves when it has loaded', async () => {
    const first = loadPayHere()
    const second = loadPayHere()
    expect(sdkScripts()).toHaveLength(1)

    const sdk = fakePayHere(() => undefined)
    window.payhere = sdk
    sdkScripts()[0].dispatchEvent(new Event('load'))

    await expect(first).resolves.toBe(sdk)
    await expect(second).resolves.toBe(sdk)
  })

  it('rejects when the script can’t load, and tries again next time', async () => {
    const failed = loadPayHere()
    sdkScripts()[0].dispatchEvent(new Event('error'))

    await expect(failed).rejects.toThrow(/couldn’t open PayHere/)
    expect(sdkScripts()).toHaveLength(0)

    void loadPayHere().catch(() => undefined)
    expect(sdkScripts()).toHaveLength(1)
  })
})

describe('payWithPayHere', () => {
  it('passes the API’s payload unchanged and reports "completed"', async () => {
    const sdk = fakePayHere((s) => s.onCompleted?.('PAY-2026-000123'))
    window.payhere = sdk

    await expect(payWithPayHere(payload)).resolves.toBe('completed')
    expect(sdk.startPayment).toHaveBeenCalledWith(payload)
  })

  it('reports "dismissed" when the window is closed', async () => {
    window.payhere = fakePayHere((s) => s.onDismissed?.())

    await expect(payWithPayHere(payload)).resolves.toBe('dismissed')
  })

  it('rejects with PayHere’s error', async () => {
    window.payhere = fakePayHere((s) => s.onError?.('Invalid hash'))

    await expect(payWithPayHere(payload)).rejects.toThrow(/Invalid hash/)
  })
})
