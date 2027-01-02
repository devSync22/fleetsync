/**
 * Dates as the order screens show them. The API sends ISO 8601 UTC; the business runs on Sri Lankan time,
 * so every label is in Asia/Colombo whatever the browser's time zone.
 */
const ZONE = 'Asia/Colombo'

/**
 * "Sept" → "Sep". Recent ICU versions (Node 22+, current browsers) spell September's en-GB short month with four
 * letters; the designs use three for every month. Wrap any en-GB `month: 'short'` label in this.
 */
export function fixMonth(label: string): string {
  return label.replace(/\bSept\b/g, 'Sep')
}

const dayKeyFormat = new Intl.DateTimeFormat('en-CA', { timeZone: ZONE, year: 'numeric', month: '2-digit', day: '2-digit' })
const timeFormat = new Intl.DateTimeFormat('en-GB', { timeZone: ZONE, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const shortDateFormat = new Intl.DateTimeFormat('en-GB', { timeZone: ZONE, day: 'numeric', month: 'short' })
const longDateFormat = new Intl.DateTimeFormat('en-GB', { timeZone: ZONE, day: 'numeric', month: 'short', year: 'numeric' })
const weekdayFormat = new Intl.DateTimeFormat('en-GB', { timeZone: ZONE, weekday: 'short' })

/** The Sri Lankan calendar day, "2026-12-08". */
export function localDay(value: string | Date): string {
  return dayKeyFormat.format(new Date(value))
}

/** Whole days from today to the given day (0 today, -1 yesterday, 1 tomorrow). */
function daysFromToday(value: string | Date, now = new Date()): number {
  return Math.round((Date.parse(localDay(value)) - Date.parse(localDay(now))) / 86_400_000)
}

/** "Mon", "Tue"… on the Sri Lankan calendar. */
export function weekdayShort(value: string | Date): string {
  return weekdayFormat.format(new Date(value))
}

/** "10:42". */
export function timeOf(value: string | Date): string {
  return timeFormat.format(new Date(value))
}

/** "8 Dec". */
export function shortDate(value: string | Date): string {
  return fixMonth(shortDateFormat.format(new Date(value)))
}

/** "Today", "Yesterday", "Tomorrow" or "8 Dec". */
export function dayLabel(value: string | Date): string {
  switch (daysFromToday(value)) {
    case 0:
      return 'Today'
    case -1:
      return 'Yesterday'
    case 1:
      return 'Tomorrow'
    default:
      return shortDate(value)
  }
}

/** "Today, 10:42" or "17 Oct, 09:30". */
export function dayTime(value: string | Date): string {
  return `${dayLabel(value)}, ${timeOf(value)}`
}

/** "21 Oct, 08:00" (no "Today"), for fixed facts like a pickup time. */
export function shortDateTime(value: string | Date): string {
  return `${shortDate(value)}, ${timeOf(value)}`
}

/** "21 Oct 2026". */
export function longDate(value: string | Date): string {
  return fixMonth(longDateFormat.format(new Date(value)))
}

/** "21 Oct 2026, 08:00". */
export function longDateTime(value: string | Date): string {
  return `${fixMonth(longDateFormat.format(new Date(value)))}, ${timeOf(value)}`
}

/** "Today, 10:42" → "today, 10:42", to use inside a sentence. */
export function inSentence(label: string): string {
  return /^(Today|Yesterday|Tomorrow)/.test(label) ? label[0].toLowerCase() + label.slice(1) : label
}

/** ISO → the browser-local "2026-12-08T18:00" a `datetime-local` input expects. */
export function toLocalInput(iso: string): string {
  const date = new Date(iso)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

/** A `datetime-local` value (browser-local) → ISO UTC for the API. */
export function fromLocalInput(value: string): string {
  return new Date(value).toISOString()
}
