import { useCallback, useState } from 'react'
import { useAction } from '@/hooks/useAction'
import { useAsyncData } from '@/hooks/useAsyncData'
import { downloadExport, exportReport, generateReport, getReportsHome } from '../services/reportsApi'
import type { ExportFormat, Report, ReportExport, ReportSettings } from '../types'

/** Filter lists, the shown report and recent exports, plus Generate, Export and Download. */
export function useReports() {
  const { state, retry } = useAsyncData(getReportsHome)
  const [generated, setGenerated] = useState<Report | null>(null)
  const [newExports, setNewExports] = useState<ReportExport[]>([])
  const generate = useAction(generateReport)
  const exporting = useAction(exportReport)
  const downloading = useAction(downloadExport)

  const report = generated ?? (state.status === 'success' ? state.data.report : null)
  const exports = state.status === 'success' ? [...newExports, ...state.data.exports] : []

  const runGenerate = useCallback(
    async (settings: ReportSettings) => {
      const result = await generate.run(settings)
      if (result) setGenerated(result)
    },
    [generate],
  )

  const runExport = useCallback(
    async (format: ExportFormat) => {
      if (!report) return
      const result = await exporting.run(report, format)
      if (result) setNewExports((previous) => [result, ...previous])
    },
    [exporting, report],
  )

  return {
    state,
    retry,
    options: state.status === 'success' ? state.data.options : null,
    report,
    exports,
    generate: runGenerate,
    generating: generate.pending,
    exportAs: runExport,
    exportingNow: exporting.pending,
    download: downloading.run,
    error: generate.error ?? exporting.error ?? downloading.error,
  }
}
