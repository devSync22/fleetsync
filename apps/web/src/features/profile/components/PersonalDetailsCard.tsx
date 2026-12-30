import { useState } from 'react'
import { Banner } from '@/components/shared/Banner'
import { SectionCard } from '@/components/shared/SectionCard'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import type { ApiError } from '@/services/apiClient'
import { cn } from '@/lib/utils'
import { fieldLabels } from '../profileFields'
import type { ProfileDetails, ProfileField } from '../types'
import { FormField } from './FormField'

type PersonalDetailsCardProps = {
  saved: ProfileDetails
  submitting: boolean
  error: ApiError | null
  onSubmit: (changes: Partial<ProfileDetails>) => Promise<boolean>
  /** "a Fleet Administrator", or "another Fleet Administrator" on an administrator's own profile. */
  reviewer?: string
}

// Only the details the Auth module stores and accepts change requests for (full-name, email, phone).
const layout: { field: ProfileField; mono?: boolean; wide?: boolean; type?: string }[] = [
  { field: 'fullName', wide: true },
  { field: 'workEmail', type: 'email' },
  { field: 'mobile', mono: true, type: 'tel' },
]

/**
 * "Personal details": edits are sent to a Fleet Administrator as change requests, not saved directly.
 * The design's "Reason for change" input is left out: the API's change request has no reason field, so it would be lost.
 */
export function PersonalDetailsCard({ saved, submitting, error, onSubmit, reviewer = 'a Fleet Administrator' }: PersonalDetailsCardProps) {
  const Reviewer = reviewer.charAt(0).toUpperCase() + reviewer.slice(1)
  const [draft, setDraft] = useState<ProfileDetails>(saved)
  const [sent, setSent] = useState(false)

  const changes = Object.fromEntries(
    layout.filter(({ field }) => draft[field].trim() !== saved[field]).map(({ field }) => [field, draft[field].trim()]),
  ) as Partial<ProfileDetails>
  const changedCount = Object.keys(changes).length

  const discard = () => setDraft(saved)

  const submit = async () => {
    if (await onSubmit(changes)) {
      discard()
      setSent(true)
    }
  }

  return (
    <SectionCard
      title="Personal details"
      subtitle={
        reviewer.startsWith('another')
          ? `Sent to ${reviewer} for approval. You can’t approve your own changes.`
          : `Changes to these details are sent to ${reviewer} for approval`
      }
    >
      <form
        className="flex flex-col gap-4 px-6 py-5"
        onSubmit={(event) => {
          event.preventDefault()
          void submit()
        }}
      >
        {sent && changedCount === 0 && (
          <Banner
            tone="success"
            title="Sent for approval"
            message={`${Reviewer} will review your change. Your details update once it is approved.`}
          />
        )}
        {error && <Banner tone="danger" title="Couldn’t send your change" message={error.message} />}

        <div className="grid gap-4 sm:grid-cols-2">
          {layout.map(({ field, mono, wide, type }) => {
            const changed = field in changes
            const id = `profile-${field}`
            return (
              <FormField
                key={field}
                id={id}
                label={fieldLabels[field]}
                helper={changed ? 'Changed — will be sent for approval' : undefined}
                className={cn(wide && 'sm:col-span-2')}
              >
                <Input
                  id={id}
                  type={type}
                  value={draft[field]}
                  aria-describedby={changed ? `${id}-helper` : undefined}
                  onChange={(event) => {
                    setSent(false)
                    setDraft((d) => ({ ...d, [field]: event.target.value }))
                  }}
                  className={cn(mono && 'font-mono', changed && 'border-2 border-brand')}
                />
              </FormField>
            )
          })}
        </div>

        <div className="flex justify-end gap-2">
          <Button type="button" variant="outline" onClick={discard} disabled={changedCount === 0 || submitting}>
            Discard
          </Button>
          <Button type="submit" disabled={changedCount === 0 || submitting}>
            {submitting ? 'Sending…' : 'Submit for approval'}
          </Button>
        </div>
      </form>
    </SectionCard>
  )
}
