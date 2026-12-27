import { afterEach, describe, expect, it, vi } from 'vitest'
import { placedLabel, weightLabel } from './format'

/** A Colombo (UTC+05:30) wall-clock time as the ISO UTC string the API sends. */
const colombo = (day: string, time: string) => new Date(`${day}T${time}:00+05:30`).toISOString()

afterEach(() => {
  vi.useRealTimers()
})

describe('weightLabel', () => {
  it('formats weights in tonnes from 1,000 kg', () => {
    expect(weightLabel(8000)).toBe('8 t')
    expect(weightLabel(6200)).toBe('6.2 t')
    expect(weightLabel(1000)).toBe('1 t')
    expect(weightLabel(800)).toBe('800 kg')
  })
})

describe('placedLabel', () => {
  it('shows today and yesterday with the time and older days by date, in Sri Lankan time', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date(colombo('2026-10-20', '12:00')))

    expect(placedLabel(colombo('2026-10-20', '09:12'))).toBe('Today, 09:12')
    expect(placedLabel(colombo('2026-10-19', '16:40'))).toBe('Yesterday, 16:40')
    expect(placedLabel(colombo('2026-10-17', '10:42'))).toBe('17 Oct')
  })

  it('uses the Sri Lankan day, not the UTC one', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date(colombo('2026-10-20', '12:00')))

    // 00:30 in Colombo on the 20th is still the 19th in UTC.
    expect(placedLabel(colombo('2026-10-20', '00:30'))).toBe('Today, 00:30')
  })
})
