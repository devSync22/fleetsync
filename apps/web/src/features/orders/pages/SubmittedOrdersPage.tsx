import { useEffect, useState } from 'react'
import { Search } from 'lucide-react'
import { useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { EmptyState } from '@/components/shared/EmptyState'
import { FilterSelect } from '@/components/shared/FilterSelect'
import { PageHeader } from '@/components/shared/PageHeader'
import { SearchInput } from '@/components/shared/SearchInput'
import { StatusTabs } from '@/components/shared/StatusTabs'
import { TableSkeleton } from '@/components/shared/TableSkeleton'
import { statusMeta } from '@/components/shared/statusTones'
import { Button } from '@/components/ui/button'
import { OrdersTable } from '../components/OrdersTable'
import { useSubmittedOrders } from '../hooks/useSubmittedOrders'
import { orderTabs, parseOrderTab } from '../orderTabs'
import type { OrderTab, PaymentStatus } from '../types'

const paymentStatuses: PaymentStatus[] = ['not-due', 'awaiting-payment', 'paid', 'payment-failed', 'refunded', 'no-payment']

/** Waits until typing pauses, so the API isn't called on every keystroke. */
function useDebounced(value: string, delayMs = 300) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs)
    return () => clearTimeout(timer)
  }, [value, delayMs])
  return debounced
}

/** "Coordinator — Submitted orders" (122:4080) and its tab frames (510:11470, 510:11983, 510:12458, 510:12957). */
export function SubmittedOrdersPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [query, setQuery] = useState('')
  const [pickupDate, setPickupDate] = useState('')
  const [payment, setPayment] = useState<'any' | PaymentStatus>('any')
  const [page, setPage] = useState(1)
  const activeTab = parseOrderTab(searchParams.get('status'))
  const search = useDebounced(query)

  const { state, retry } = useSubmittedOrders({ tab: activeTab.id, search, pickupDate, payment, page })

  // A different tab or filter starts again from the first page.
  function selectTab(tab: OrderTab) {
    setPage(1)
    setSearchParams((params) => {
      const next = new URLSearchParams(params)
      if (tab === 'all-open') next.delete('status')
      else next.set('status', tab)
      return next
    })
  }

  function changeQuery(value: string) {
    setPage(1)
    setQuery(value)
  }

  function changePickupDate(value: string) {
    setPage(1)
    setPickupDate(value)
  }

  function changePayment(value: 'any' | PaymentStatus) {
    setPage(1)
    setPayment(value)
  }

  function clearFilters() {
    setPage(1)
    setQuery('')
    setPickupDate('')
    setPayment('any')
  }

  const data = state.status === 'success' ? state.data : null
  const tabs = orderTabs.map((tab) => ({ id: tab.id, label: tab.label, count: data?.tabCounts[tab.id] }))
  const filtered = search.trim() !== '' || pickupDate !== '' || payment !== 'any'
  const pageCount = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1
  const from = data && data.totalCount > 0 ? (data.page - 1) * data.pageSize + 1 : 0
  const to = data ? from + data.items.length - (data.items.length > 0 ? 1 : 0) : 0

  return (
    <div className="flex flex-col gap-6">
      <PageHeader
        title="Submitted orders"
        description="Transport orders from customers. Quote new orders, then create a trip once the customer has paid."
        actions={
          // TODO: download the order list once the export endpoint exists
          <Button type="button" variant="outline">
            Export
          </Button>
        }
      />

      <StatusTabs label="Order status" tabs={tabs} activeId={activeTab.id} onChange={selectTab} />

      {state.status === 'loading' && (
        <div aria-busy="true" aria-label="Loading orders">
          <TableSkeleton rows={8} />
        </div>
      )}

      {state.status === 'error' && (
        <Banner
          tone="danger"
          title="Couldn’t load orders"
          message={state.error.message}
          action={
            <Button type="button" variant="outline" size="sm" onClick={retry}>
              Try again
            </Button>
          }
        />
      )}

      {data && (
        <section className="overflow-hidden rounded-xl border bg-card">
          <div className="flex flex-wrap items-center gap-3 border-b px-5 py-3.5">
            <SearchInput
              value={query}
              onChange={changeQuery}
              placeholder="Search order ID, customer or city"
              label="Search orders"
              className="w-[280px] border-0 bg-secondary py-2.5"
            />
            <label className="flex items-center gap-2 rounded-lg border border-line bg-card px-3 py-2 text-[13px] focus-within:ring-3 focus-within:ring-ring/50">
              <span className="text-muted-foreground">Pickup</span>
              <input
                type="date"
                aria-label="Pickup date"
                value={pickupDate}
                onChange={(event) => changePickupDate(event.target.value)}
                className="bg-transparent outline-none"
              />
            </label>
            <FilterSelect
              label="Payment status"
              value={payment}
              onChange={changePayment}
              className="w-[190px]"
              options={[
                { id: 'any', label: 'All payment statuses' },
                ...paymentStatuses.map((p) => ({ id: p, label: statusMeta[p].label })),
              ]}
            />
            <p className="ml-auto text-[13px] text-muted-foreground">
              {data.totalCount > data.pageSize ? `Showing ${from}–${to} of ${data.totalCount}` : `Showing ${data.totalCount}`}
              {activeTab.hint && ` · ${activeTab.hint}`}
            </p>
          </div>

          {data.items.length > 0 ? (
            <>
              <OrdersTable orders={data.items} showQuotation={activeTab.id === 'quoted'} />
              {pageCount > 1 && (
                <div className="flex items-center justify-end gap-3 border-t px-5 py-3">
                  <span className="text-[13px] text-muted-foreground">
                    Page {data.page} of {pageCount}
                  </span>
                  <Button type="button" variant="outline" size="sm" disabled={data.page <= 1} onClick={() => setPage(data.page - 1)}>
                    Previous
                  </Button>
                  <Button type="button" variant="outline" size="sm" disabled={data.page >= pageCount} onClick={() => setPage(data.page + 1)}>
                    Next
                  </Button>
                </div>
              )}
            </>
          ) : filtered ? (
            <EmptyState
              bare
              icon={Search}
              tone="accent"
              title="No matching orders"
              description={`No orders in “${activeTab.label}” match these filters.`}
              action={
                <Button type="button" variant="outline" onClick={clearFilters}>
                  Clear filters
                </Button>
              }
            />
          ) : (
            <EmptyState bare icon={activeTab.empty.icon} title={activeTab.empty.title} description={activeTab.empty.description} />
          )}
        </section>
      )}
    </div>
  )
}
