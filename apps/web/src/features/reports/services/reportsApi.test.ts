import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { buildPeriods, periodRange } from '../reportOptions'
import type { ReportSettings } from '../types'
import { type ApiReport, type ApiReportExport, exportReport, generateReport, getReportOptions, toReport, toReportExport } from './reportsApi'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn(), post: vi.fn() } }
})

const get = vi.mocked(apiClient.get)
const post = vi.mocked(apiClient.post)

const settings: ReportSettings = { type: 'trip-summary', period: '2026-12-01_2026-12-17', base: 'all', customer: 'all' }

const apiReport: ApiReport = {
  type: 'trip-summary',
  title: 'Trip summary',
  from: '2026-12-01',
  to: '2026-12-17',
  periodLabel: '1 – 17 Dec 2026',
  scope: 'all bases, all customers',
  scopeNote: null,
  generatedAt: '2026-11-03T05:02:00Z',
  generatedBy: 'Nimal Perera',
  stats: [{ label: 'Trips completed', value: '186', note: 'With 31 vehicles' }],
  chart: { title: 'Trips completed per day', unit: 'trips', bars: [{ label: '1', value: 9 }] },
  table: {
    columns: ['Vehicle type', 'Trips'],
    rows: [{ cells: [{ text: 'Heavy · 14 t', number: null }, { text: '112', number: 112 }] }],
    total: { cells: [{ text: 'Total', number: null }, { text: '186', number: 186 }] },
  },
}

const apiExport: ApiReportExport = {
  id: 'e1',
  type: 'trip-summary',
  title: 'Trip summary · 1 – 17 Dec 2026',
  format: 'pdf',
  fileName: 'trip-summary_2026-12-01_2026-12-17.pdf',
  createdByName: 'Nimal Perera',
  createdAt: '2026-11-03T05:02:00Z',
}

beforeEach(() => vi.clearAllMocks())
afterEach(() => vi.useRealTimers())

describe('toReport', () => {
  it('keeps the values as the API wrote them and says who made it, when and for what', () => {
    const report = toReport(apiReport, settings)

    expect(report.subtitle).toBe('Generated 3 Nov at 10:32 by Nimal Perera · all bases, all customers')
    expect(report.table.rows).toEqual([['Heavy · 14 t', '112']])
    expect(report.table.total).toEqual(['Total', '186'])
    expect(report.settings).toBe(settings)
  })
})

describe('toReportExport', () => {
  it('names the format and day', () => {
    expect(toReportExport(apiExport)).toMatchObject({ format: 'PDF', by: 'Nimal Perera', dateLabel: '3 Nov' })
  })
})

describe('generateReport', () => {
  it('sends the period, and only the filters that are set', async () => {
    get.mockResolvedValue({ data: apiReport })

    await generateReport({ ...settings, type: 'driver-activity', base: 'Kandy depot' })

    expect(get).toHaveBeenCalledWith('/reports/driver-activity', {
      params: { from: '2026-12-01', to: '2026-12-17', base: 'Kandy depot', customerId: undefined },
    })
  })
})

describe('getReportOptions', () => {
  it('turns bases and customers into filter options', async () => {
    get.mockResolvedValue({ data: { bases: ['Colombo depot'], customers: [{ id: 'c1', name: 'Kandy Builders' }] } })

    expect(await getReportOptions()).toEqual({
      bases: [{ id: 'Colombo depot', label: 'Colombo depot' }],
      customers: [{ id: 'c1', label: 'Kandy Builders' }],
    })
  })
})

describe('exportReport', () => {
  it('asks the API to keep the same report as a file, then downloads it', async () => {
    post.mockResolvedValue({ data: apiExport })
    get.mockResolvedValue({ data: new Blob(['%PDF']) })
    URL.createObjectURL = vi.fn(() => 'blob:report')
    URL.revokeObjectURL = vi.fn()
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})

    const created = await exportReport(toReport(apiReport, { ...settings, customer: 'c1' }), 'PDF')

    expect(post).toHaveBeenCalledWith('/reports/exports', {
      type: 'trip-summary',
      from: '2026-12-01',
      to: '2026-12-17',
      base: undefined,
      customerId: 'c1',
      format: 'pdf',
    })
    expect(get).toHaveBeenCalledWith('/reports/exports/e1/file', { responseType: 'blob' })
    expect(click).toHaveBeenCalled()
    expect(created.fileName).toBe('trip-summary_2026-12-01_2026-12-17.pdf')
  })
})

describe('buildPeriods', () => {
  it('offers this month to date, the two months before and the quarters, in Sri Lankan days', () => {
    // 17 Dec 2026, 02:00 in Colombo (still 16 Dec in UTC).
    const periods = buildPeriods(new Date('2026-12-16T20:30:00Z'))

    expect(periods.map((p) => p.label)).toEqual(['This month · 1 – 17 Dec 2026', 'Nov 2026', 'Oct 2026', 'Q4 2026 to date', 'Q3 2026'])
    expect(periodRange(periods[0].id)).toEqual({ from: '2026-12-01', to: '2026-12-17' })
    expect(periodRange(periods[1].id)).toEqual({ from: '2026-11-01', to: '2026-11-30' })
    expect(periodRange(periods[4].id)).toEqual({ from: '2026-07-01', to: '2026-09-30' })
  })

  it('goes back into last year in January', () => {
    const periods = buildPeriods(new Date('2027-01-10T06:00:00Z'))

    expect(periods.map((p) => p.label)).toEqual(['This month · 1 – 10 Jan 2027', 'Dec 2026', 'Nov 2026', 'Q1 2027 to date', 'Q4 2026'])
    expect(periodRange(periods[2].id)).toEqual({ from: '2026-11-01', to: '2026-11-30' })
  })
})
