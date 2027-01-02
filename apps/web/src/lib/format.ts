import { dayLabel, shortDate, timeOf } from './localTime'

/*
 * Small labels shared by the customer features (My orders, Order details, the customer Dashboard), so they read the
 * same everywhere.
 */

const weightFormat = new Intl.NumberFormat('en-LK', { maximumFractionDigits: 1 })

/** 8000 → "8 t", 6200 → "6.2 t", 800 → "800 kg". */
export function weightLabel(kg: number): string {
  return kg >= 1000 ? `${weightFormat.format(kg / 1000)} t` : `${weightFormat.format(kg)} kg`
}

/** "Today, 09:12" / "Yesterday, 16:40" for recent orders, "17 Oct" for older ones (when an order was placed). */
export function placedLabel(createdAt: string): string {
  const day = dayLabel(createdAt)
  return day === 'Today' || day === 'Yesterday' ? `${day}, ${timeOf(createdAt)}` : shortDate(createdAt)
}
