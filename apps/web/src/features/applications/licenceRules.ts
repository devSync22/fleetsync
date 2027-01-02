const SIX_MONTHS_MS = 182 * 24 * 60 * 60 * 1000

/**
 * Licence expiry rule from the review checklist: the licence should stay valid for more than
 * 6 months. Returns what is wrong (shown as a warning on the Review page), or null when it's fine.
 */
export function expiryProblem(expiry: string): string | null {
  const date = new Date(expiry)
  if (Number.isNaN(date.getTime())) return 'The expiry date isn’t a valid date'
  if (date.getTime() <= Date.now()) return 'This licence has expired'
  if (date.getTime() - Date.now() < SIX_MONTHS_MS) return 'Expires within 6 months'
  return null
}
