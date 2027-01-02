import { StatusBadge } from '@/components/shared/StatusBadge'
import { tableStyles as t } from '@/components/shared/tableStyles'
import type { LookupItem } from '../types'

type LookupTableProps = {
  items: LookupItem[]
  nameHeader: string
  detailHeader: string
}

/**
 * Read-only table for the fixed reference lists (vehicle types, cargo types, depots, licence classes). They are values
 * in the API's code (depots are the vehicles' home bases), so there is nothing to switch off or edit here (KAN-233).
 * These tabs have no frame of their own, so they reuse the Service types table style.
 */
export function LookupTable({ items, nameHeader, detailHeader }: LookupTableProps) {
  return (
    <div className="overflow-x-auto rounded-xl border bg-card">
      <table className={t.table}>
        <thead className={t.headRow}>
          <tr>
            <th scope="col" className={t.th}>{nameHeader}</th>
            <th scope="col" className={t.th}>{detailHeader}</th>
            <th scope="col" className={t.th}>Status</th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <tr key={item.id} className={t.row}>
              <td className={`${t.td} font-medium whitespace-nowrap`}>{item.name}</td>
              <td className={t.td}>{item.detail || '–'}</td>
              <td className={t.td}>
                <StatusBadge status="active" />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
