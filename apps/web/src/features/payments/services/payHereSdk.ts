import { ApiError } from '@/services/apiClient'
import type { PayHereCheckout } from './paymentsMapping'

/*
 * PayHere's JavaScript SDK (https://support.payhere.lk/api-&-mobile-sdk/javascript-sdk). Only the Payment page loads
 * it. The card details are entered in PayHere's own window; FleetSync never sees them. The outcome the SDK reports
 * is only a hint: the result page asks the API, which trusts nothing but PayHere's signed notify.
 */

export const PAYHERE_SDK_URL = 'https://www.payhere.lk/lib/payhere.js'

export interface PayHereSdk {
  startPayment(payment: PayHereCheckout): void
  onCompleted: ((orderId: string) => void) | null
  onDismissed: (() => void) | null
  onError: ((error: string) => void) | null
}

declare global {
  interface Window {
    payhere?: PayHereSdk
  }
}

let loading: Promise<PayHereSdk> | null = null

const unavailable = () =>
  new ApiError('We couldn’t open PayHere. Check your connection and try again. No money was taken.')

/** Adds the SDK script once and resolves when `window.payhere` is ready; a failed load can be tried again. */
export function loadPayHere(): Promise<PayHereSdk> {
  if (window.payhere) return Promise.resolve(window.payhere)
  loading ??= new Promise<PayHereSdk>((resolve, reject) => {
    const script = document.createElement('script')
    script.src = PAYHERE_SDK_URL
    script.async = true
    script.onload = () => (window.payhere ? resolve(window.payhere) : reject(unavailable()))
    script.onerror = () => {
      script.remove()
      reject(unavailable())
    }
    document.head.appendChild(script)
  }).catch((error: unknown) => {
    loading = null
    throw error
  })
  return loading
}

/** What the customer did in PayHere's window. */
export type PayHereOutcome = 'completed' | 'dismissed'

/**
 * Opens PayHere's window with the API's signed payload. Resolves to "completed" (PayHere says it's done; the
 * notify decides whether it was paid) or "dismissed" (closed without paying); rejects when PayHere reports an error.
 */
export async function payWithPayHere(payload: PayHereCheckout): Promise<PayHereOutcome> {
  const payhere = await loadPayHere()
  return new Promise<PayHereOutcome>((resolve, reject) => {
    payhere.onCompleted = () => resolve('completed')
    payhere.onDismissed = () => resolve('dismissed')
    payhere.onError = (error) =>
      reject(new ApiError(`PayHere couldn’t start the payment (${error}). No money was taken. Please try again.`))
    payhere.startPayment(payload)
  })
}

/** Tests only: forget a loaded or loading SDK. */
export function resetPayHereForTests() {
  loading = null
  delete window.payhere
}
