import { describe, expect, it } from 'vitest'
import { formatDate, formatDateTime } from './utils'

describe('formatDate', () => {
  it('writes September as "Sep"', () => {
    expect(formatDate(new Date(2026, 8, 14))).toBe('14 Sep 2026')
  })

  it('keeps the other months as they were', () => {
    expect(formatDate(new Date(2026, 9, 26))).toBe('26 Oct 2026')
  })

  it('formatDateTime uses the same month', () => {
    expect(formatDateTime(new Date(2026, 8, 14, 9, 5))).toBe('14 Sep 2026, 09:05')
  })
})
