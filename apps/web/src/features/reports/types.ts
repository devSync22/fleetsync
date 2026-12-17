export type ReportType = 'trip-summary' | 'vehicle-utilisation' | 'driver-activity' | 'orders-payments'
export type ExportFormat = 'PDF' | 'Excel'

/** What the coordinator picks before Generate. `base` and `customer` are 'all' or a home base / customer id. */
export interface ReportSettings {
  type: ReportType
  /** A period id from `buildPeriods`: "2026-12-01_2026-12-17". */
  period: string
  base: string
  customer: string
}

export interface FilterOption {
  id: string
  label: string
}

/** The Base and Customer lists, from the API. */
export interface ReportFilterOptions {
  bases: FilterOption[]
  customers: FilterOption[]
}

export interface ReportStat {
  label: string
  value: string
  note: string
}

export interface Report {
  type: ReportType
  title: string
  periodLabel: string
  /** "Generated today at 10:32 by Nimal Perera · all bases, all customers". */
  subtitle: string
  /** Why a filter didn't apply, e.g. "Orders have no base, so the base filter doesn't apply." */
  scopeNote: string | null
  /** The settings the report was made with, so Export makes the same report. */
  settings: ReportSettings
  stats: ReportStat[]
  chart: {
    title: string
    /** Unit for the tooltip, e.g. "trips". */
    unit: string
    bars: { label: string; value: number }[]
  }
  table: {
    columns: string[]
    rows: string[][]
    total: string[] | null
  }
}

export interface ReportExport {
  id: string
  title: string
  format: ExportFormat
  fileName: string
  by: string
  dateLabel: string
}
