import { describe, expect, it } from 'vitest'
import { fixMonth, longDateTime, shortDate, shortDateTime, weekdayShort } from './localTime'

// 14 Sep 2026, 10:00 in Colombo (UTC+5:30). Modern ICU spells en-GB September "Sept"; the designs use "Sep".
const september = '2026-09-14T04:30:00Z'

describe('fixMonth', () => {
  it('shortens "Sept" and leaves other months and words alone', () => {
    expect(fixMonth('14 Sept 2026')).toBe('14 Sep 2026')
    expect(fixMonth('Mon, 14 Sept')).toBe('Mon, 14 Sep')
    expect(fixMonth('14 Sep 2026')).toBe('14 Sep 2026')
    expect(fixMonth('8 Dec')).toBe('8 Dec')
    expect(fixMonth('September')).toBe('September')
  })
})

describe('September labels', () => {
  it('shortDate gives "14 Sep"', () => {
    expect(shortDate(september)).toBe('14 Sep')
  })

  it('shortDateTime gives "14 Sep, 10:00"', () => {
    expect(shortDateTime(september)).toBe('14 Sep, 10:00')
  })

  it('longDateTime gives "14 Sep 2026, 10:00"', () => {
    expect(longDateTime(september)).toBe('14 Sep 2026, 10:00')
  })
})

describe('weekdayShort', () => {
  it('names the Sri Lankan day, whatever the UTC day is', () => {
    expect(weekdayShort(september)).toBe('Mon')
    // 20:00 UTC on Monday 14 Sep is already Tuesday 01:30 in Colombo.
    expect(weekdayShort('2026-09-14T20:00:00Z')).toBe('Tue')
  })
})
