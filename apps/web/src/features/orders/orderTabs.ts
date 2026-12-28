import { Archive, Clock, FilePen, Package, Truck, type LucideIcon } from 'lucide-react'
import type { OrderTab } from './types'

/** The Submitted orders tabs. The API decides which orders belong to each (GET /orders?tab=…). */
type OrderTabConfig = {
  id: OrderTab
  label: string
  /** Shown after "Showing x of y" in the table toolbar. */
  hint: string | null
  empty: { icon: LucideIcon; title: string; description: string }
}

export const orderTabs: OrderTabConfig[] = [
  {
    id: 'all-open',
    label: 'All open',
    hint: null,
    empty: { icon: Package, title: 'No open orders', description: 'Orders customers submit will appear here.' },
  },
  {
    id: 'needs-quotation',
    label: 'Needs quotation',
    hint: 'waiting for a quotation',
    empty: { icon: FilePen, title: 'No orders need a quotation', description: 'New orders will appear here for you to review and quote.' },
  },
  {
    id: 'quoted',
    label: 'Quoted',
    hint: 'waiting for the customer',
    empty: { icon: Clock, title: 'No quotations waiting', description: 'Quoted orders stay here until the customer accepts or declines.' },
  },
  {
    id: 'ready-for-trip',
    label: 'Ready for a trip',
    hint: 'accepted and paid',
    empty: { icon: Truck, title: 'No orders ready for a trip', description: 'Orders appear here once the customer has accepted and paid.' },
  },
  {
    id: 'closed',
    label: 'Closed',
    hint: null,
    empty: { icon: Archive, title: 'No closed orders', description: 'Delivered, declined, expired and cancelled orders move here.' },
  },
]

export function parseOrderTab(value: string | null): OrderTabConfig {
  return orderTabs.find((tab) => tab.id === value) ?? orderTabs[0]
}
