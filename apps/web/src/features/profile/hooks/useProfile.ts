import { useCallback, useState } from 'react'
import { useAuth } from '@/contexts/AuthContext'
import { useAction } from '@/hooks/useAction'
import { useAsyncData } from '@/hooks/useAsyncData'
import { changePassword, getProfileOverview, submitChangeRequests } from '../services/profileApi'
import type { ProfileDetails } from '../types'

/**
 * The signed-in user's profile, change requests and security summary, plus the actions on the Profile & settings
 * page. The API reads the user from the session, so the same hook serves every role.
 */
export function useProfile() {
  const { signIn } = useAuth()
  const { state, retry, reload } = useAsyncData(getProfileOverview)
  /** Set after a successful password change, for the "Password updated" banner (cleared on the next page load). */
  const [passwordChangedAt, setPasswordChangedAt] = useState<string | null>(null)

  const submitting = useAction(submitChangeRequests)
  const updatingPassword = useAction(changePassword)

  const overview = state.status === 'success' ? state.data : null

  const submitChanges = useCallback(
    async (changes: Partial<ProfileDetails>) => {
      const done = (await submitting.run(changes)) !== undefined
      // Reload quietly either way: a partly sent batch still added requests to the list.
      reload()
      return done
    },
    [submitting, reload],
  )

  const updatePassword = useCallback(
    async (current: string, next: string) => {
      const session = await updatingPassword.run(current, next)
      if (!session) return false
      // The old session was revoked: switch to the new one, or the next call would sign the user out.
      signIn(session)
      setPasswordChangedAt(new Date().toISOString())
      // Picks up "password last changed" and the new event in the activity list.
      reload()
      return true
    },
    [updatingPassword, signIn, reload],
  )

  return {
    state,
    retry,
    overview,
    submitChanges,
    submitting: submitting.pending,
    submitError: submitting.error,
    updatePassword,
    updatingPassword: updatingPassword.pending,
    passwordError: updatingPassword.error,
    passwordChangedAt,
  }
}
