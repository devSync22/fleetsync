import { useCallback, useState } from 'react'
import { ApiError } from '@/services/apiClient'

/**
 * A download started from a button (an invoice PDF…): which one is downloading, and the last failure.
 * `download(key)` resolves when done; on failure `error` holds an ApiError with a message the page can show.
 */
export function useDownload(run: (key: string) => Promise<void>) {
  const [downloading, setDownloading] = useState<string | null>(null)
  const [error, setError] = useState<ApiError | null>(null)

  const download = useCallback(
    async (key: string) => {
      setDownloading(key)
      setError(null)
      try {
        await run(key)
      } catch (caught) {
        setError(caught instanceof ApiError ? caught : new ApiError('The download failed. Please try again.'))
      } finally {
        setDownloading(null)
      }
    },
    [run],
  )

  return { download, downloading, error }
}
