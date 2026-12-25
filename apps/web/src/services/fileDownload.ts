import { apiClient, ApiError, toApiError } from './apiClient'

/*
 * Downloads a file the API sends (a PDF, an Excel export…) through apiClient, so the access token is sent and
 * refreshed like any other call, and saves it with the given name. Used by the customer Payments and Dashboard
 * features for invoices.
 */

/** Saves a blob through the browser as `fileName`. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
  URL.revokeObjectURL(url)
}

function readText(blob: Blob): Promise<string> {
  if (typeof blob.text === 'function') return blob.text()
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(String(reader.result ?? ''))
    reader.onerror = () => reject(reader.error ?? new Error('Couldn’t read the response.'))
    reader.readAsText(blob)
  })
}

/**
 * With `responseType: 'blob'` an error response's ProblemDetails arrive as a Blob too, so apiClient can't read its
 * errorCode or detail. This reads it back into a normal ApiError (status kept); anything else is returned as it is.
 */
export async function fromBlobError(error: ApiError): Promise<ApiError> {
  const body: unknown = error.extensions
  if (!(body instanceof Blob)) return error
  try {
    const problem = JSON.parse(await readText(body)) as Record<string, unknown>
    const message = typeof problem.detail === 'string' ? problem.detail : typeof problem.title === 'string' ? problem.title : 'Request failed'
    return new ApiError(message, error.status, problem)
  } catch {
    return new ApiError('The file couldn’t be downloaded. Please try again.', error.status)
  }
}

/** GETs `path` (relative to the API base, like every apiClient call) as a file and saves it as `fileName`. */
export async function downloadFile(path: string, fileName: string): Promise<void> {
  let blob: Blob
  try {
    const { data } = await apiClient.get<Blob>(path, { responseType: 'blob' })
    blob = data
  } catch (caught) {
    throw await fromBlobError(toApiError(caught))
  }
  saveBlob(blob, fileName)
}
