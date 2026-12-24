import { describe, expect, it } from 'vitest'
import { emptyDraft } from './newOrderOptions'
import { deliverByText, formatDayMonth, formatLongDay, formatShortDay, pickupWhenLong, pickupWhenShort } from './newOrderFormat'

// Thursday 17 September 2026: en-GB in modern ICU gives "Sept", the wizard shows "Sep".
const thursday = new Date(2026, 8, 17)
const pickup = { ...emptyDraft.pickup, date: '2026-09-17', time: '08:00' }

describe('wizard date labels in September', () => {
  it('formatLongDay gives "Thu, 17 Sep 2026"', () => {
    expect(formatLongDay(thursday)).toBe('Thu, 17 Sep 2026')
  })

  it('formatShortDay gives "Thu 17 Sep"', () => {
    expect(formatShortDay(thursday)).toBe('Thu 17 Sep')
  })

  it('formatDayMonth gives "17 Sep"', () => {
    expect(formatDayMonth(thursday)).toBe('17 Sep')
  })

  it('the summary card and Review step show "Sep"', () => {
    expect(pickupWhenShort(pickup)).toBe('Thu 17 Sep, 08:00')
    expect(pickupWhenLong(pickup)).toBe('Thu, 17 Sep 2026 · 08:00')
  })

  it('deliver-by on another day shows "Sep"', () => {
    const destination = { ...emptyDraft.destination, deliverByDate: '2026-09-18', deliverByTime: '15:00' }
    expect(deliverByText(destination, pickup.date, false)).toBe('18 Sep, before 15:00')
  })
})
