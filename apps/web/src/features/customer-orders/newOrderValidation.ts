import { combine, parseDate, parseNumber } from './newOrderFormat'
import { DESCRIPTION_MAX, packingTypes } from './newOrderOptions'
import type { NewOrderDraft, NewOrderErrors, NewOrderStep } from './types'

/*
 * Validation for the New transport order wizard: one function per step, each returning
 * field → message for every problem it finds (empty object when the step is fine).
 */

export const PHONE_HINT = 'Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.'

/**
 * A Sri Lankan mobile or landline number in the one form the API saves, "0771234567"; null when it isn't one.
 * Spaces and dashes are ignored. Accepted: 0, a non-zero digit and 8 more digits ("077 123 4567", "011 234 5678"),
 * or +94, a non-zero digit and 8 more ("+94 77 123 4567" → "0771234567"). Same rule as the API's PlaceOrderContracts.cs.
 */
export function normalizeSriLankanPhone(value: string): string | null {
  const compact = value.replace(/[\s-]/g, '')
  if (/^0[1-9]\d{8}$/.test(compact)) return compact
  if (/^\+94[1-9]\d{8}$/.test(compact)) return `0${compact.slice(3)}`
  return null
}

export function isSriLankanPhone(value: string) {
  return normalizeSriLankanPhone(value) !== null
}

function phoneError(value: string) {
  if (!value.trim()) return 'Enter a phone number.'
  return isSriLankanPhone(value) ? undefined : PHONE_HINT
}

const required = (value: string, message: string) => (value.trim() ? undefined : message)

const tooLong = (value: string, max = DESCRIPTION_MAX) =>
  value.length > max ? `Keep it to ${max} characters (now ${value.length}).` : undefined

/** The API's limit for the unit size (it is copied onto the trip, which keeps 100 characters). */
export const UNIT_SIZE_MAX = 100

/** The API's limits for a pickup or destination address and for a contact or receiver name (PlaceOrderContracts.cs). */
export const ADDRESS_MAX = 300
export const CONTACT_NAME_MAX = 150

/** Required text within a length limit: the missing message first, then "Keep it to N characters (now M).". */
const requiredText = (value: string, message: string, max: number) => required(value, message) ?? tooLong(value, max)

/** Drops fields without a message so `Object.keys(errors).length` counts real errors. */
function clean(errors: NewOrderErrors): NewOrderErrors {
  return Object.fromEntries(Object.entries(errors).filter(([, message]) => message)) as NewOrderErrors
}

/** Step 1 — pickup and destination. `now` is a parameter so the rules can be tested. */
export function validateRoute({ pickup, destination }: NewOrderDraft, now = new Date()): NewOrderErrors {
  const errors: NewOrderErrors = {
    'pickup.address': requiredText(pickup.address, 'Enter the pickup address.', ADDRESS_MAX),
    'pickup.city': required(pickup.city, 'Choose the pickup city.'),
    'pickup.date': required(pickup.date, 'Choose a pickup date.'),
    'pickup.time': required(pickup.time, 'Choose a pickup time.'),
    'pickup.contactName': requiredText(pickup.contactName, 'Enter the contact person’s name.', CONTACT_NAME_MAX),
    'pickup.contactPhone': phoneError(pickup.contactPhone),
    'destination.address': requiredText(destination.address, 'Enter the destination address.', ADDRESS_MAX),
    'destination.city': required(destination.city, 'Choose the destination city.'),
    'destination.receiverName': requiredText(destination.receiverName, 'Enter the receiver’s name.', CONTACT_NAME_MAX),
    'destination.receiverPhone': phoneError(destination.receiverPhone),
  }

  // Pickup in the future: a past day is a date error; today at a time that has passed is a time error.
  const pickupDay = parseDate(pickup.date)
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate())
  if (pickupDay && pickupDay < today) {
    errors['pickup.date'] = 'Choose a date from today onwards.'
  } else if (pickupDay && pickup.time) {
    const pickupAt = combine(pickup.date, pickup.time)
    if (pickupAt && pickupAt <= now) errors['pickup.time'] = 'This time has already passed. Choose a later time.'
  }

  // Deliver-by (optional) must be after pickup. A time without a date means the pickup day.
  if (destination.deliverByDate || destination.deliverByTime) {
    const pickupAt = combine(pickup.date, pickup.time)
    const deliverDate = destination.deliverByDate || pickup.date
    const deliverAt = combine(deliverDate, destination.deliverByTime, '23:59')
    if (destination.deliverByDate && !parseDate(destination.deliverByDate)) {
      errors['destination.deliverByDate'] = 'Choose a valid date.'
    } else if (pickupAt && deliverAt && deliverAt <= pickupAt) {
      errors['destination.deliverByDate'] = 'Deliver-by must be after the pickup date and time.'
    }
  }

  return clean(errors)
}

/** Step 2 — cargo and handling. */
export function validateCargo({ cargo }: NewOrderDraft): NewOrderErrors {
  const unit = cargo.packing ? packingTypes[cargo.packing].unit[1] : 'units'
  const weight = parseNumber(cargo.weightKg)
  const quantity = parseNumber(cargo.quantity)

  return clean({
    'cargo.cargoType': required(cargo.cargoType, 'Choose the cargo type.'),
    'cargo.packing': cargo.packing ? undefined : 'Choose how the cargo is packed.',
    'cargo.weightKg': !cargo.weightKg.trim()
      ? 'Enter the total weight.'
      : Number.isFinite(weight) && weight > 0
        ? undefined
        : 'Enter a weight above 0 kg, e.g. 8000.',
    'cargo.quantity': !cargo.quantity.trim()
      ? `Enter the number of ${unit}.`
      : Number.isInteger(quantity) && quantity > 0
        ? undefined
        : 'Enter a whole number above 0.',
    'cargo.unitSize': tooLong(cargo.unitSize, UNIT_SIZE_MAX),
    'cargo.description': tooLong(cargo.description),
    'cargo.noteForCoordinator': tooLong(cargo.noteForCoordinator),
  })
}

/** Errors for one step; the Review step re-checks everything. */
export function validateStep(step: NewOrderStep, draft: NewOrderDraft, now = new Date()): NewOrderErrors {
  if (step === 1) return validateRoute(draft, now)
  if (step === 2) return validateCargo(draft)
  return { ...validateRoute(draft, now), ...validateCargo(draft) }
}
