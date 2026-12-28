import { useCallback, useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import { CircleCheck, Clock, RefreshCw, Send, TriangleAlert } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { EmptyState } from '@/components/shared/EmptyState'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { KpiCard } from '@/components/shared/KpiCard'
import { KpiCardSkeleton } from '@/components/shared/KpiCardSkeleton'
import { PageHeader } from '@/components/shared/PageHeader'
import { SearchInput } from '@/components/shared/SearchInput'
import { SectionCard } from '@/components/shared/SectionCard'
import { StatusTabs } from '@/components/shared/StatusTabs'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useAction } from '@/hooks/useAction'
import { useAsyncData } from '@/hooks/useAsyncData'
import { EmailDetailDialog } from '../components/EmailDetailDialog'
import { EmailLogsTable } from '../components/EmailLogsTable'
import { SendTestEmailDialog } from '../components/SendTestEmailDialog'
import {
  EMAIL_STATUS_TABS,
  PAGE_SIZE_OPTIONS,
  totalEmailCount,
} from '../emailStatuses'
import { cancelEmail, listEmailLogs, retryEmail } from '../services/emailApi'
import type { EmailLogSummary, EmailSendResult, EmailStatusFilter } from '../types'

type FeedbackState = {
  title: string
  message: string
  inspectEmailId?: string
}

function parseStatusParam(raw: string | null): EmailStatusFilter {
  const match = EMAIL_STATUS_TABS.find((tab) => tab.id === raw)
  return match ? match.id : 'all'
}

export function EmailManagementPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const activeStatus = parseStatusParam(searchParams.get('status'))

  const [recipientInput, setRecipientInput] = useState('')
  const [sourceModuleInput, setSourceModuleInput] = useState('')
  const [recipientFilter, setRecipientFilter] = useState('')
  const [sourceModuleFilter, setSourceModuleFilter] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(20)

  const [selectedEmailId, setSelectedEmailId] = useState<string | null>(null)
  const [testDialogOpen, setTestDialogOpen] = useState(false)
  const [busyLogId, setBusyLogId] = useState<string | null>(null)
  const [feedback, setFeedback] = useState<FeedbackState | null>(null)

  const debounceRef = useRef<number | null>(null)

  useEffect(() => {
    return () => {
      if (debounceRef.current !== null) window.clearTimeout(debounceRef.current)
    }
  }, [])

  const loadLogs = useCallback(
    () =>
      listEmailLogs({
        status: activeStatus === 'all' ? undefined : activeStatus,
        recipient: recipientFilter || undefined,
        sourceModule: sourceModuleFilter || undefined,
        page,
        pageSize,
      }),
    [activeStatus, recipientFilter, sourceModuleFilter, page, pageSize],
  )

  const { state, retry: refreshLogs } = useAsyncData(loadLogs)
  const retryAction = useAction(retryEmail)
  const cancelAction = useAction(cancelEmail)

  const data = state.status === 'success' ? state.data : null
  const activeTabDef = EMAIL_STATUS_TABS.find((t) => t.id === activeStatus) ?? EMAIL_STATUS_TABS[0]
  const rowError = retryAction.error ?? cancelAction.error

  function scheduleFilterCommit(nextRecipient: string, nextSourceModule: string) {
    if (debounceRef.current !== null) window.clearTimeout(debounceRef.current)
    debounceRef.current = window.setTimeout(() => {
      setRecipientFilter(nextRecipient.trim())
      setSourceModuleFilter(nextSourceModule.trim())
      setPage(1)
    }, 250)
  }

  function handleRecipientChange(next: string) {
    setRecipientInput(next)
    scheduleFilterCommit(next, sourceModuleInput)
  }

  function handleSourceModuleChange(next: string) {
    setSourceModuleInput(next)
    scheduleFilterCommit(recipientInput, next)
  }

  function clearFilters() {
    if (debounceRef.current !== null) window.clearTimeout(debounceRef.current)
    setRecipientInput('')
    setSourceModuleInput('')
    setRecipientFilter('')
    setSourceModuleFilter('')
    setPage(1)
  }

  function selectStatusTab(nextStatus: EmailStatusFilter) {
    setPage(1)
    setSearchParams((params) => {
      const next = new URLSearchParams(params)
      if (nextStatus === 'all') next.delete('status')
      else next.set('status', nextStatus)
      return next
    })
  }

  function changePageSize(nextValue: string) {
    const parsed = Number(nextValue)
    if (!Number.isFinite(parsed) || parsed <= 0) return
    setPageSize(parsed)
    setPage(1)
  }

  async function handleInlineRetry(item: EmailLogSummary) {
    setFeedback(null)
    setBusyLogId(item.id)
    try {
      const updated = await retryAction.run(item.id)
      if (!updated) return
      setFeedback({
        title: 'Retry queued',
        message: `Email "${item.subject}" has been queued for another delivery attempt.`,
      })
      refreshLogs()
    } finally {
      setBusyLogId(null)
    }
  }

  async function handleInlineCancel(item: EmailLogSummary) {
    setFeedback(null)
    setBusyLogId(item.id)
    try {
      const ok = await cancelAction.run(item.id)
      if (ok === null) return
      setFeedback({
        title: 'Email cancelled',
        message: `Stopped pending dispatch for "${item.subject}".`,
      })
      refreshLogs()
    } finally {
      setBusyLogId(null)
    }
  }

  function handleTestSent(result: EmailSendResult, recipient: string) {
    setTestDialogOpen(false)
    setFeedback({
      title: result.deduplicated ? 'Existing test email reused' : 'Test email queued',
      message: `Dispatched to ${recipient} (status: ${result.status}).`,
      inspectEmailId: result.emailLogId,
    })
    refreshLogs()
  }

  function handleDetailMutated(message: string) {
    setFeedback({
      title: 'Delivery log updated',
      message,
    })
    refreshLogs()
  }

  const pageCount = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1
  const currentPage = data ? data.page : page
  const startItem = data && data.totalCount > 0 ? (data.page - 1) * data.pageSize + 1 : 0
  const endItem = data ? Math.min(data.totalCount, data.page * data.pageSize) : 0
  const hasTextFilters = Boolean(recipientInput.trim() || sourceModuleInput.trim())

  const tabs = EMAIL_STATUS_TABS.map((tab) => ({
    id: tab.id,
    label: tab.label,
    count: data
      ? tab.id === 'all'
        ? totalEmailCount(data.statusCounts)
        : data.statusCounts[tab.id]
      : undefined,
  }))

  return (
    <div className="flex flex-col gap-6">
      <PageHeader
        title="Email delivery"
        description="Monitor outbound email logs, inspect failure reasons, retry failed deliveries, and send test messages."
        actions={
          <>
            <Button type="button" variant="outline" onClick={refreshLogs}>
              <RefreshCw className="size-4" aria-hidden />
              Refresh
            </Button>
            <Button type="button" onClick={() => setTestDialogOpen(true)}>
              <Send className="size-4" aria-hidden />
              Send test email
            </Button>
          </>
        }
      />

      {feedback && (
        <Banner
          tone="success"
          title={feedback.title}
          message={feedback.message}
          action={
            <div className="flex items-center gap-2">
              {feedback.inspectEmailId && (
                <Button
                  type="button"
                  size="sm"
                  variant="outline"
                  onClick={() => setSelectedEmailId(feedback.inspectEmailId ?? null)}
                >
                  Inspect log
                </Button>
              )}
              <Button type="button" size="sm" variant="ghost" onClick={() => setFeedback(null)}>
                Dismiss
              </Button>
            </div>
          }
        />
      )}

      {rowError && (
        <Banner tone="danger" title={rowError.title} message={rowError.detail} />
      )}

      {state.status === 'loading' && !data && (
        <div aria-busy="true" aria-label="Loading email delivery logs" className="flex flex-col gap-6">
          <div className="grid grid-cols-2 gap-4 xl:grid-cols-4">
            {Array.from({ length: 4 }, (_, idx) => (
              <KpiCardSkeleton key={idx} />
            ))}
          </div>
          <TableSkeleton rows={6} />
        </div>
      )}

      {state.status === 'error' && (
        <Banner
          tone="danger"
          title="Couldn’t load email logs"
          message={state.error.message}
          action={
            <Button type="button" variant="outline" size="sm" onClick={refreshLogs}>
              Try again
            </Button>
          }
        />
      )}

      {data && (
        <>
          <div className="grid grid-cols-2 gap-4 xl:grid-cols-4">
            <KpiCard
              icon={Clock}
              tone="pending"
              label="Pending dispatch"
              value={data.statusCounts.queued + data.statusCounts.retrying}
              meta={`${data.statusCounts.queued} queued · ${data.statusCounts.retrying} retrying`}
            />
            <KpiCard
              icon={Send}
              tone="info"
              label="Sending"
              value={data.statusCounts.sending}
              meta="Currently in active transport"
            />
            <KpiCard
              icon={CircleCheck}
              tone="success"
              label="Sent"
              value={data.statusCounts.sent}
              meta="Accepted by mail transport"
            />
            <KpiCard
              icon={TriangleAlert}
              tone="danger"
              label="Failed"
              value={data.statusCounts.failed}
              meta="Needs review or manual retry"
            />
          </div>

          <SectionCard
            title="Delivery logs"
            subtitle="Click any subject or View to inspect recipient metadata, attempts, and provider errors."
            action={
              <div className="flex flex-wrap items-center gap-2.5">
                <SearchInput
                  value={recipientInput}
                  onChange={handleRecipientChange}
                  placeholder="Filter by recipient email…"
                  label="Filter by recipient email"
                  className="w-64 border-0 bg-secondary"
                />
                <Input
                  type="search"
                  value={sourceModuleInput}
                  onChange={(event) => handleSourceModuleChange(event.target.value)}
                  placeholder="Source module (e.g. auth)"
                  aria-label="Filter by source module"
                  className="h-[34px] w-56 border-0 bg-secondary text-[13px]"
                />
                <FilterSelect
                  label="Rows per page"
                  value={String(pageSize)}
                  options={PAGE_SIZE_OPTIONS}
                  onChange={changePageSize}
                  className="w-[140px]"
                />
                {hasTextFilters && (
                  <Button type="button" variant="ghost" size="sm" onClick={clearFilters}>
                    Clear
                  </Button>
                )}
              </div>
            }
          >
            <div className="px-5 pt-3">
              <StatusTabs
                label="Email delivery status"
                tabs={tabs}
                activeId={activeStatus}
                onChange={selectStatusTab}
              />
            </div>

            {data.items.length > 0 ? (
              <>
                <EmailLogsTable
                  items={data.items}
                  busyLogId={busyLogId}
                  onInspect={(id) => setSelectedEmailId(id)}
                  onRetry={(item) => void handleInlineRetry(item)}
                  onCancel={(item) => void handleInlineCancel(item)}
                />
                <nav aria-label="Email logs pagination" className="flex flex-wrap items-center gap-2 border-t px-5 py-3">
                  <p className="flex-1 text-xs text-muted-foreground">
                    Showing {startItem}–{endItem} of {data.totalCount} · Page {currentPage} of {pageCount}
                  </p>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={currentPage <= 1}
                    onClick={() => setPage((p) => Math.max(1, p - 1))}
                  >
                    Previous
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={currentPage >= pageCount}
                    onClick={() => setPage((p) => Math.min(pageCount, p + 1))}
                  >
                    Next
                  </Button>
                </nav>
              </>
            ) : (
              <EmptyState
                bare
                icon={activeTabDef.empty.icon}
                title={activeTabDef.empty.title}
                description={
                  hasTextFilters
                    ? 'No email logs matched the current recipient or source module filters.'
                    : activeTabDef.empty.description
                }
                action={
                  hasTextFilters ? (
                    <Button type="button" variant="outline" size="sm" onClick={clearFilters}>
                      Clear filters
                    </Button>
                  ) : undefined
                }
              />
            )}
          </SectionCard>
        </>
      )}

      {selectedEmailId && (
        <EmailDetailDialog
          key={selectedEmailId}
          emailId={selectedEmailId}
          open={Boolean(selectedEmailId)}
          onClose={() => setSelectedEmailId(null)}
          onMutated={handleDetailMutated}
        />
      )}

      <SendTestEmailDialog
        key={testDialogOpen ? 'open' : 'closed'}
        open={testDialogOpen}
        onClose={() => setTestDialogOpen(false)}
        onSent={handleTestSent}
      />
    </div>
  )
}
