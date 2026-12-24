import { useCallback, useState } from 'react'
import { useNavigate } from 'react-router'
import { useAction } from '@/hooks/useAction'
import { ApiError } from '@/services/apiClient'
import { emptyDraft, fieldId } from '../newOrderOptions'
import { validateStep } from '../newOrderValidation'
import { createOrder } from '../services/customerOrdersApi'
import { toWizardErrors } from '../services/customerOrdersMapping'
import type {
  HandlingFlag,
  NewOrderCargo,
  NewOrderDestination,
  NewOrderDraft,
  NewOrderErrors,
  NewOrderField,
  NewOrderPickup,
  NewOrderStep,
} from '../types'

const noAttempts: Record<NewOrderStep, boolean> = { 1: false, 2: false, 3: false }

/** The step that shows a field: pickup and destination are on Route, everything else on Cargo. */
function stepOf(field: NewOrderField): NewOrderStep {
  return field.startsWith('cargo.') ? 2 : 1
}

function focusFirst(errors: NewOrderErrors) {
  const first = Object.keys(errors)[0] as NewOrderField | undefined
  if (first) document.getElementById(fieldId(first))?.focus()
}

/**
 * State of the New transport order wizard. The draft lives here (not globally), so Back,
 * Next and the Review "Edit" links keep everything typed until the page is left.
 *
 * Errors appear for a step once Next was pressed on it, then update as the user types.
 */
export function useNewOrderWizard() {
  const navigate = useNavigate()
  const [draft, setDraft] = useState<NewOrderDraft>(emptyDraft)
  const [step, setStep] = useState<NewOrderStep>(1)
  const [attempted, setAttempted] = useState(noAttempts)
  const [confirmed, setConfirmed] = useState(false)
  const [confirmError, setConfirmError] = useState(false)
  // The API's 400 field errors, shown on the matching fields until the customer edits the form again.
  const [serverErrors, setServerErrors] = useState<NewOrderErrors>({})
  const [serverMessages, setServerMessages] = useState<string[]>([])

  const place = useCallback(async (order: NewOrderDraft) => {
    setServerErrors({})
    setServerMessages([])
    try {
      return await createOrder(order)
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 400 && Object.keys(caught.fieldErrors).length > 0) {
        const { fields, other } = toWizardErrors(caught.fieldErrors)
        setServerErrors(fields)
        setServerMessages(other)
        const first = Object.keys(fields)[0] as NewOrderField | undefined
        if (first) {
          setStep(stepOf(first))
          setTimeout(() => focusFirst(fields))
        }
      }
      throw caught
    }
  }, [])
  const submit = useAction(place)

  const clearServerErrors = useCallback(() => {
    setServerErrors({})
    setServerMessages([])
  }, [])

  const errors: NewOrderErrors = {
    ...serverErrors,
    ...(attempted[1] || attempted[3] ? validateStep(1, draft) : {}),
    ...(attempted[2] || attempted[3] ? validateStep(2, draft) : {}),
  }

  const setPickup = useCallback(<K extends keyof NewOrderPickup>(key: K, value: NewOrderPickup[K]) => {
    clearServerErrors()
    setDraft((d) => ({ ...d, pickup: { ...d.pickup, [key]: value } }))
  }, [clearServerErrors])

  const setDestination = useCallback(<K extends keyof NewOrderDestination>(key: K, value: NewOrderDestination[K]) => {
    clearServerErrors()
    setDraft((d) => ({ ...d, destination: { ...d.destination, [key]: value } }))
  }, [clearServerErrors])

  const setCargo = useCallback(<K extends keyof NewOrderCargo>(key: K, value: NewOrderCargo[K]) => {
    clearServerErrors()
    setDraft((d) => ({ ...d, cargo: { ...d.cargo, [key]: value } }))
  }, [clearServerErrors])

  const toggleHandling = useCallback((flag: HandlingFlag) => {
    clearServerErrors()
    setDraft((d) => {
      const has = d.cargo.handling.includes(flag)
      const handling = has ? d.cargo.handling.filter((f) => f !== flag) : [...d.cargo.handling, flag]
      return { ...d, cargo: { ...d.cargo, handling } }
    })
  }, [clearServerErrors])

  /** Shows this step's errors and moves on only when there are none. */
  function next() {
    setAttempted((a) => ({ ...a, [step]: true }))
    const stepErrors = validateStep(step, draft)
    if (Object.keys(stepErrors).length > 0) {
      focusFirst(stepErrors)
      return
    }
    if (step < 3) setStep((step + 1) as NewOrderStep)
  }

  function back() {
    if (step > 1) setStep((step - 1) as NewOrderStep)
  }

  /** Review → "Edit" jumps straight to a step; what was typed stays. */
  function goTo(target: NewOrderStep) {
    setStep(target)
  }

  function setConfirmedValue(value: boolean) {
    setConfirmed(value)
    if (value) setConfirmError(false)
  }

  async function submitOrder() {
    setAttempted({ 1: true, 2: true, 3: true })
    // The draft may have become invalid since its step was passed (e.g. the pickup time is now in the past).
    for (const s of [1, 2] as const) {
      const stepErrors = validateStep(s, draft)
      if (Object.keys(stepErrors).length > 0) {
        setStep(s)
        return
      }
    }
    if (!confirmed) {
      setConfirmError(true)
      return
    }
    const created = await submit.run(draft)
    if (created) navigate(`/customer/orders/${created.orderId}`)
    // On failure useAction keeps the error and the draft stays as typed.
  }

  return {
    draft,
    step,
    errors,
    setPickup,
    setDestination,
    setCargo,
    toggleHandling,
    next,
    back,
    goTo,
    confirmed,
    confirmError,
    setConfirmed: setConfirmedValue,
    submitOrder,
    submitting: submit.pending,
    submitError: generalError(submit.error, serverErrors, serverMessages),
  }
}

/**
 * The error for the banner under the Review step. A 400 whose errors all sit on fields needs no banner (the wizard
 * jumps to the first one); errors no field can show (e.g. handling) are listed instead of the generic title.
 */
function generalError(error: ApiError | null, fieldErrors: NewOrderErrors, messages: string[]): ApiError | null {
  if (!error || error.status !== 400 || Object.keys(error.fieldErrors).length === 0) return error
  if (messages.length > 0) return new ApiError(messages.join(' '), 400)
  return Object.keys(fieldErrors).length > 0 ? null : error
}
