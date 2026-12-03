import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { Banner } from '@/components/shared/Banner'
import { PageHeader } from '@/components/shared/PageHeader'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { downloadCsv } from '@/lib/csv'
import { AllUsersTab } from '../components/AllUsersTab'
import { DeactivateUserDialog } from '../components/DeactivateUserDialog'
import { UserProfileSheet } from '../components/UserProfileSheet'
import { getUsersExport } from '../services/adminUsersApi'
import type { UserAccount } from '../types'

/**
 * "Admin — User accounts" (56:646) with the row menu (82:1345), View profile sheet (83:1486) and
 * Deactivate account (106:3155). The open profile lives in the URL (`?user=<id>`).
 *
 * The frames also have Drivers, Customer companies and Roles & permissions tabs, Create user and
 * Change role. The API has no endpoints for those yet, so they are hidden (their components still
 * run on adminUsersMockApi.ts, ready to wire up).
 */
export function UserAccountsPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const profileId = searchParams.get('user')

  const [deactivateTarget, setDeactivateTarget] = useState<UserAccount | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  // Bumped after a change so the list reloads.
  const [listVersion, setListVersion] = useState(0)
  const exporter = useAction(getUsersExport)

  function openProfile(userId: string | null) {
    setSearchParams((params) => {
      const next = new URLSearchParams(params)
      if (userId) next.set('user', userId)
      else next.delete('user')
      return next
    })
  }

  async function exportUsers() {
    const table = await exporter.run()
    if (table) downloadCsv(table.fileName, table.header, table.rows)
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader
        title="User accounts"
        description="Everyone who can sign in — staff, drivers and customer companies. New accounts come from approved applications."
        actions={
          <Button type="button" variant="outline" onClick={exportUsers} disabled={exporter.pending}>
            {exporter.pending ? 'Exporting…' : 'Export'}
          </Button>
        }
      />

      {notice && <Banner tone="success" title="Saved" message={notice} action={<Button type="button" variant="ghost" size="sm" onClick={() => setNotice(null)}>Dismiss</Button>} />}
      {exporter.error && <Banner tone="danger" title="Couldn’t export" message={exporter.error.message} />}

      <AllUsersTab key={listVersion} onView={openProfile} onDeactivate={setDeactivateTarget} />

      {profileId && (
        <UserProfileSheet
          // Remount after a change, so the sheet shows the new status.
          key={`${profileId}-${listVersion}`}
          userId={profileId}
          onClose={() => openProfile(null)}
          onDeactivate={setDeactivateTarget}
        />
      )}

      {deactivateTarget && (
        <DeactivateUserDialog
          user={deactivateTarget}
          onClose={() => setDeactivateTarget(null)}
          onDeactivated={(user) => {
            setDeactivateTarget(null)
            setNotice(`${user.name}’s account was deactivated and their sessions were ended.`)
            setListVersion((v) => v + 1)
          }}
        />
      )}
    </div>
  )
}
