import { apiClient } from '@/services/apiClient'
import { dayLabel, inSentence, timeOf } from '@/lib/localTime'
import { ALL, buildPeriods, periodRange } from '../reportOptions'
import type { ExportFormat, Report, ReportExport, ReportFilterOptions, ReportSettings, ReportType } from '../types'

/*
 * Reports & Data Export, backed by the Reports module (docs/design/reports-plan.md):
 *   GET  /api/reports/options              → Base and Customer lists
 *   GET  /api/reports/{type}?from&to&base&customerId → the report
 *   POST /api/reports/exports              → keeps the report as a PDF or Excel file
 *   GET  /api/reports/exports?limit=       → Recent exports
 *   GET  /api/reports/exports/{id}/file    → the kept file
 */

export interface ApiReport {
  type: ReportType
  title: string
  from: string
  to: string
  periodLabel: string
  scope: string
  scopeNote: string | null
  generatedAt: string
  generatedBy: string
  stats: { label: string; value: string; note: string }[]
  chart: { title: string; unit: string; bars: { label: string; value: number }[] }
  table: {
    columns: string[]
    rows: { cells: { text: string; number: number | null }[] }[]
    total: { cells: { text: string; number: number | null }[] } | null
  }
}

export interface ApiReportExport {
  id: string
  type: ReportType
  title: string
  format: 'pdf' | 'excel'
  fileName: string
  createdByName: string
  createdAt: string
}

interface ApiReportOptions {
  bases: string[]
  customers: { id: string; name: string }[]
}

export const defaultSettings = (): ReportSettings => ({
  type: 'trip-summary',
  period: buildPeriods()[0].id,
  base: ALL,
  customer: ALL,
})

/** The query the report endpoints take: the period plus the filters that aren't "all". */
function query(settings: ReportSettings) {
  const { from, to } = periodRange(settings.period)
  return {
    from,
    to,
    base: settings.base === ALL ? undefined : settings.base,
    customerId: settings.customer === ALL ? undefined : settings.customer,
  }
}

export function toReport(data: ApiReport, settings: ReportSettings): Report {
  const cells = (row: { cells: { text: string }[] }) => row.cells.map((c) => c.text)
  return {
    type: data.type,
    title: data.title,
    periodLabel: data.periodLabel,
    subtitle: `Generated ${inSentence(dayLabel(data.generatedAt))} at ${timeOf(data.generatedAt)} by ${data.generatedBy} · ${data.scope}`,
    scopeNote: data.scopeNote,
    settings,
    stats: data.stats,
    chart: data.chart,
    table: { columns: data.table.columns, rows: data.table.rows.map(cells), total: data.table.total ? cells(data.table.total) : null },
  }
}

export function toReportExport(data: ApiReportExport): ReportExport {
  return {
    id: data.id,
    title: data.title,
    format: data.format === 'pdf' ? 'PDF' : 'Excel',
    fileName: data.fileName,
    by: data.createdByName,
    dateLabel: dayLabel(data.createdAt),
  }
}

export async function getReportOptions(): Promise<ReportFilterOptions> {
  const { data } = await apiClient.get<ApiReportOptions>('/reports/options')
  return {
    bases: data.bases.map((b) => ({ id: b, label: b })),
    customers: data.customers.map((c) => ({ id: c.id, label: c.name })),
  }
}

export async function generateReport(settings: ReportSettings): Promise<Report> {
  const { data } = await apiClient.get<ApiReport>(`/reports/${settings.type}`, { params: query(settings) })
  return toReport(data, settings)
}

export async function getRecentExports(limit = 5): Promise<ReportExport[]> {
  const { data } = await apiClient.get<ApiReportExport[]>('/reports/exports', { params: { limit } })
  return data.map(toReportExport)
}

/** The options, recent exports and the default report, loaded together when the page opens. */
export async function getReportsHome(): Promise<{ options: ReportFilterOptions; exports: ReportExport[]; report: Report }> {
  const [options, exports, report] = await Promise.all([getReportOptions(), getRecentExports(), generateReport(defaultSettings())])
  return { options, exports, report }
}

/** Saves a downloaded file through the browser. */
function saveFile(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
  URL.revokeObjectURL(url)
}

export async function downloadExport(item: Pick<ReportExport, 'id' | 'fileName'>): Promise<void> {
  const { data } = await apiClient.get<Blob>(`/reports/exports/${item.id}/file`, { responseType: 'blob' })
  saveFile(data, item.fileName)
}

/** Keeps the report as a file (the API makes it again with the same settings), then downloads it. */
export async function exportReport(report: Report, format: ExportFormat): Promise<ReportExport> {
  const { data } = await apiClient.post<ApiReportExport>('/reports/exports', {
    type: report.settings.type,
    ...query(report.settings),
    format: format === 'PDF' ? 'pdf' : 'excel',
  })
  const created = toReportExport(data)
  await downloadExport(created)
  return created
}
