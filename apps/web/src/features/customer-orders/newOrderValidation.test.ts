import { describe, expect, it } from 'vitest'
import { DESCRIPTION_MAX, emptyDraft } from './newOrderOptions'
import {
  ADDRESS_MAX,
  CONTACT_NAME_MAX,
  isSriLankanPhone,
  normalizeSriLankanPhone,
  PHONE_HINT,
  UNIT_SIZE_MAX,
  validateCargo,
  validateRoute,
  validateStep,
} from './newOrderValidation'
import type { NewOrderDraft } from './types'

/** "Now" for every rule: 15 Sep 2026, 10:00 local time. */
const now = new Date(2026, 8, 15, 10, 0)

/** A complete, valid draft (Sri Lankan data, pickup two days after `now`). */
const valid: NewOrderDraft = {
  pickup: {
    address: 'No. 215, Nawala Road',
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
    receiverPhone: '071-555-0192',
  },
  cargo: { ...emptyDraft.cargo, cargoType: 'Ceramic tiles', packing: 'pallets', weightKg: '8,000', quantity: '16' },
}

const withPickup = (pickup: Partial<NewOrderDraft['pickup']>): NewOrderDraft => ({ ...valid, pickup: { ...valid.pickup, ...pickup } })
const withDestination = (destination: Partial<NewOrderDraft['destination']>): NewOrderDraft => ({
  ...valid,
  destination: { ...valid.destination, ...destination },
})
const withCargo = (cargo: Partial<NewOrderDraft['cargo']>): NewOrderDraft => ({ ...valid, cargo: { ...valid.cargo, ...cargo } })

describe('Sri Lankan phone numbers', () => {
  it.each([
    ['mobile', '077 123 4567', '0771234567'],
    ['mobile with dashes', '071-555-0192', '0715550192'],
    ['landline', '011 234 5678', '0112345678'],
    ['landline (spaced like the API test)', ' 011 2 345 678 ', '0112345678'],
    ['+94 mobile', '+94 77 123 4567', '0771234567'],
    ['+94 landline', '+94-11-234-5678', '0112345678'],
  ])('accepts a %s and saves it as 0XXXXXXXXX', (_, typed, saved) => {
    expect(isSriLankanPhone(typed)).toBe(true)
    expect(normalizeSriLankanPhone(typed)).toBe(saved)
  })

  it.each([
    ['too short', '077 123 456'],
    ['too long', '077 123 45678'],
    ['+94, too short', '+94 77 123 456'],
    ['+94, too long', '+94 77 123 45678'],
    ['starting with 00', '0094 77 123 4567'],
    ['0 then 0', '0012345678'],
    ['+94 then 0', '+94 077 123 4567'],
    ['letters', '077 123 45G7'],
    ['all letters', 'phone'],
    ['no leading 0 or +', '94 77 123 4567'],
  ])('rejects a number %s with the hint', (_, typed) => {
    expect(isSriLankanPhone(typed)).toBe(false)
    expect(normalizeSriLankanPhone(typed)).toBeNull()
    expect(validateRoute(withPickup({ contactPhone: typed }), now)).toEqual({ 'pickup.contactPhone': PHONE_HINT })
  })

  it('words the hint with a mobile and a landline example', () => {
    expect(PHONE_HINT).toBe('Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.')
  })
})

describe('validateRoute', () => {
  it('accepts a complete route', () => {
    expect(validateRoute(valid, now)).toEqual({})
  })

  it('names every missing field', () => {
    expect(validateRoute(emptyDraft, now)).toEqual({
      'pickup.address': 'Enter the pickup address.',
      'pickup.city': 'Choose the pickup city.',
      'pickup.date': 'Choose a pickup date.',
      'pickup.time': 'Choose a pickup time.',
      'pickup.contactName': 'Enter the contact person’s name.',
      'pickup.contactPhone': 'Enter a phone number.',
      'destination.address': 'Enter the destination address.',
      'destination.city': 'Choose the destination city.',
      'destination.receiverName': 'Enter the receiver’s name.',
      'destination.receiverPhone': 'Enter a phone number.',
    })
  })

  it('treats blank text as missing', () => {
    expect(validateRoute(withPickup({ address: '   ' }), now)).toEqual({ 'pickup.address': 'Enter the pickup address.' })
  })

  it('shows the phone hint for a number in the wrong form', () => {
    expect(validateRoute(withPickup({ contactPhone: '77 214 5590' }), now)).toEqual({
      'pickup.contactPhone': 'Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.',
    })
  })

  it('keeps addresses within 300 characters and names within 150, like the API', () => {
    const address = 'a'.repeat(ADDRESS_MAX + 1)
    const name = 'n'.repeat(CONTACT_NAME_MAX + 1)
    expect(ADDRESS_MAX).toBe(300)
    expect(CONTACT_NAME_MAX).toBe(150)

    expect(validateRoute({ ...withPickup({ address, contactName: name }), destination: { ...valid.destination, address, receiverName: name } }, now)).toEqual({
      'pickup.address': 'Keep it to 300 characters (now 301).',
      'pickup.contactName': 'Keep it to 150 characters (now 151).',
      'destination.address': 'Keep it to 300 characters (now 301).',
      'destination.receiverName': 'Keep it to 150 characters (now 151).',
    })
    expect(
      validateRoute(withPickup({ address: 'a'.repeat(ADDRESS_MAX), contactName: 'n'.repeat(CONTACT_NAME_MAX) }), now),
    ).toEqual({})
  })

  it('refuses a pickup day in the past as a date error', () => {
    expect(validateRoute(withPickup({ date: '2026-09-14' }), now)).toEqual({ 'pickup.date': 'Choose a date from today onwards.' })
  })

  it('refuses a time that has passed today as a time error, and allows a later one', () => {
    expect(validateRoute(withPickup({ date: '2026-09-15', time: '10:00' }), now)).toEqual({
      'pickup.time': 'This time has already passed. Choose a later time.',
    })
    expect(validateRoute(withPickup({ date: '2026-09-15', time: '10:01' }), now)).toEqual({})
  })

  it('wants deliver-by after the pickup date and time', () => {
    const tooEarly = { 'destination.deliverByDate': 'Deliver-by must be after the pickup date and time.' }
    expect(validateRoute(withDestination({ deliverByDate: '2026-09-16' }), now)).toEqual(tooEarly)
    expect(validateRoute(withDestination({ deliverByDate: '2026-09-17', deliverByTime: '08:00' }), now)).toEqual(tooEarly)
    expect(validateRoute(withDestination({ deliverByDate: '2026-09-17', deliverByTime: '17:00' }), now)).toEqual({})
  })

  it('reads a deliver-by date alone as the end of that day', () => {
    expect(validateRoute(withDestination({ deliverByDate: '2026-09-17' }), now)).toEqual({})
  })

  it('reads a deliver-by time alone as the pickup day', () => {
    expect(validateRoute(withDestination({ deliverByTime: '07:00' }), now)).toEqual({
      'destination.deliverByDate': 'Deliver-by must be after the pickup date and time.',
    })
    expect(validateRoute(withDestination({ deliverByTime: '18:00' }), now)).toEqual({})
  })

  it('refuses a deliver-by date that isn’t a date', () => {
    expect(validateRoute(withDestination({ deliverByDate: '17/09/2026' }), now)).toEqual({
      'destination.deliverByDate': 'Choose a valid date.',
    })
  })
})

describe('validateCargo', () => {
  it('accepts complete cargo, with a weight written as "8,000"', () => {
    expect(validateCargo(valid)).toEqual({})
  })

  it('names every missing field, counting units generically before packing is chosen', () => {
    expect(validateCargo(emptyDraft)).toEqual({
      'cargo.cargoType': 'Choose the cargo type.',
      'cargo.packing': 'Choose how the cargo is packed.',
      'cargo.weightKg': 'Enter the total weight.',
      'cargo.quantity': 'Enter the number of units.',
    })
  })

  it('asks for the packing’s unit once packing is chosen', () => {
    expect(validateCargo(withCargo({ quantity: '' }))).toEqual({ 'cargo.quantity': 'Enter the number of pallets.' })
  })

  it.each(['0', '-5', 'heavy'])('refuses a weight of "%s"', (weightKg) => {
    expect(validateCargo(withCargo({ weightKg }))).toEqual({ 'cargo.weightKg': 'Enter a weight above 0 kg, e.g. 8000.' })
  })

  it.each(['0', '2.5', '-1', 'ten'])('refuses a quantity of "%s"', (quantity) => {
    expect(validateCargo(withCargo({ quantity }))).toEqual({ 'cargo.quantity': 'Enter a whole number above 0.' })
  })

  it('keeps the unit size within the API’s limit', () => {
    expect(validateCargo(withCargo({ unitSize: 'x'.repeat(UNIT_SIZE_MAX) }))).toEqual({})
    expect(validateCargo(withCargo({ unitSize: 'x'.repeat(UNIT_SIZE_MAX + 1) }))).toEqual({
      'cargo.unitSize': `Keep it to ${UNIT_SIZE_MAX} characters (now ${UNIT_SIZE_MAX + 1}).`,
    })
  })

  it('keeps the description and the coordinator note within the limit', () => {
    const long = 'x'.repeat(DESCRIPTION_MAX + 1)
    const message = `Keep it to ${DESCRIPTION_MAX} characters (now ${DESCRIPTION_MAX + 1}).`
    expect(validateCargo(withCargo({ description: long, noteForCoordinator: long }))).toEqual({
      'cargo.description': message,
      'cargo.noteForCoordinator': message,
    })
    expect(validateCargo(withCargo({ description: 'x'.repeat(DESCRIPTION_MAX) }))).toEqual({})
  })
})

describe('validateStep', () => {
  const broken: NewOrderDraft = { ...withPickup({ address: '' }), cargo: { ...valid.cargo, cargoType: '' } }

  it('checks only the route on step 1 and only the cargo on step 2', () => {
    expect(Object.keys(validateStep(1, broken, now))).toEqual(['pickup.address'])
    expect(Object.keys(validateStep(2, broken, now))).toEqual(['cargo.cargoType'])
  })

  it('re-checks everything on the Review step', () => {
    expect(Object.keys(validateStep(3, broken, now)).sort()).toEqual(['cargo.cargoType', 'pickup.address'])
    expect(validateStep(3, valid, now)).toEqual({})
  })
})
