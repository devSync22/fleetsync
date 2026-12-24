import { createProbeToken } from './support/db.ts'
import { apiUrl, password } from './support/env.ts'

/**
 * Runs once before any test. Stops the run unless the API reads the local fleetsync_dev database: a reset token
 * written only to the local database must be found through the API. The check signs in to nothing and writes
 * nothing through the API, so an API on another database (a hosted one included) is never changed by it.
 */
export default async function globalSetup() {
  password()
  const probe = createProbeToken()
  try {
    const response = await fetch(`${apiUrl}/api/auth/reset-password/lookup`, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ token: probe.raw }),
    }).catch(() => null)
    if (!response?.ok) {
      throw new Error(
        `The API at ${apiUrl} ${response ? `can't see the local fleetsync_dev data (${response.status})` : 'is not reachable'}. ` +
          'Start it against the local database before running the tests.',
      )
    }
  } finally {
    probe.remove()
  }
}
