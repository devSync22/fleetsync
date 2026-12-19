/** The API the dev proxy forwards to (same variable as vite.config.ts). */
export const apiUrl = process.env.API_PROXY_TARGET ?? 'http://localhost:5215'

export type Role = 'coordinator' | 'customer' | 'driver' | 'mechanic'

export const emailOf = (role: Role) => `${role}@fleetsync.local`

/** The dev test accounts' shared password, only ever read from the environment. */
export function password(): string {
  const value = process.env.E2E_PASSWORD
  if (!value) throw new Error('Set E2E_PASSWORD to the dev test accounts password (Auth:DevTestAccounts:Password in user-secrets).')
  return value
}

/** A text no other test or run will send, so a test only ever looks at its own data. */
export const uniqueText = (label: string) => `${label} ${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 6)}`
