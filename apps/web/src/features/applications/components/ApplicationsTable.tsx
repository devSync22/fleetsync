import { CircleCheck, Copy, Eye, TriangleAlert } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { InitialsAvatar } from '@/components/shared/InitialsAvatar'
import { RowActionsMenu } from '@/components/shared/RowActionsMenu'
import { StatusBadge } from '@/components/shared/StatusBadge'
import { tableStyles as t } from '@/components/shared/tableStyles'
import { Button } from '@/components/ui/button'
import { cn, initialsOf } from '@/lib/utils'
import { applicantTypeLabels, requestedRoleLabels } from '../labels'
import type { ApplicationSummary, ApplicationTab } from '../types'

/** Two-line cell: value, muted detail. */
function TwoLine({ primary, secondary, mono = false }: { primary: string; secondary: string; mono?: boolean }) {
  return (
    <div className="flex flex-col whitespace-nowrap">
      <span className={cn('text-[13px]', mono && 'font-mono')}>{primary}</span>
      <span className="text-xs text-muted-foreground">{secondary}</span>
    </div>
  )
}

/** Approved tab: whether the account exists yet (staff activate it by setting a password). */
function accountLabel(app: ApplicationSummary) {
  return app.requestedRole === 'customer' || app.activated ? 'Active' : 'Awaiting activation'
}

/**
 * Applications table. The Approved tab shows whether the account is active yet; the other tabs show
 * whether the applicant verified their email. An open application that can be decided now gets a dark
 * "Review" button; a customer who hasn't verified their email yet only gets "View" (the API won't
 * approve them until they do).
 *
 * The list endpoint has no decision date, reviewer or reason, so those show on the Review page only.
 */
export function ApplicationsTable({ applications, tab }: { applications: ApplicationSummary[]; tab: ApplicationTab }) {
  const navigate = useNavigate()

  return (
    <div className="overflow-x-auto">
      <table className={t.table}>
        <thead className={t.headRow}>
          <tr>
            <th scope="col" className={t.th}>Applicant</th>
            <th scope="col" className={t.th}>Type</th>
            <th scope="col" className={t.th}>Requested role</th>
            <th scope="col" className={t.th}>Submitted</th>
            <th scope="col" className={t.th}>{tab === 'approved' ? 'Account' : 'Email'}</th>
            <th scope="col" className={t.th}>Status</th>
            <th scope="col" className={`${t.th} text-right`}>Actions</th>
          </tr>
        </thead>
        <tbody>
          {applications.map((app) => {
            const reviewPath = `/admin/applications/${app.id}`
            const canReview = app.status === 'pending-review' && (app.requestedRole !== 'customer' || app.emailVerified)
            return (
              <tr key={app.id} className={t.row}>
                <td className={t.td}>
                  <div className="flex items-center gap-3">
                    <InitialsAvatar initials={initialsOf(app.name)} tone={app.type === 'company' ? 'neutral' : 'accent'} />
                    <div className="flex flex-col whitespace-nowrap">
                      <Link to={reviewPath} className="text-[13px] font-medium hover:underline">
                        {app.name}
                      </Link>
                      <span className="font-mono text-xs text-muted-foreground">{app.applicationId}</span>
                    </div>
                  </div>
                </td>
                <td className={t.td}>{applicantTypeLabels[app.type]}</td>
                <td className={`${t.td} whitespace-nowrap`}>{requestedRoleLabels[app.requestedRole]}</td>
                <td className={t.td}>
                  <TwoLine primary={app.submittedLabel} secondary={app.submittedAt} />
                </td>
                <td className={t.td}>
                  {tab === 'approved' ? (
                    <span className="whitespace-nowrap">{accountLabel(app)}</span>
                  ) : (
                    <span className={cn('flex items-center gap-1.5 whitespace-nowrap', !app.emailVerified && 'text-pending')}>
                      {app.emailVerified ? (
                        <CircleCheck className="size-4 text-success" aria-hidden />
                      ) : (
                        <TriangleAlert className="size-4" aria-hidden />
                      )}
                      {app.emailVerified ? 'Verified' : 'Not verified'}
                    </span>
                  )}
                </td>
                <td className={t.td}>
                  <StatusBadge status={app.status} />
                </td>
                <td className={t.td}>
                  <div className="flex items-center justify-end gap-2">
                    <Button asChild size="sm" variant={canReview ? 'default' : 'outline'}>
                      <Link to={reviewPath}>{canReview ? 'Review' : 'View'}</Link>
                    </Button>
                    <RowActionsMenu
                      label={`More actions for ${app.name}`}
                      title={app.name}
                      subtitle={app.applicationId}
                      actions={[
                        { label: 'Open application', description: 'Details, documents and checks', icon: Eye, onSelect: () => navigate(reviewPath) },
                        {
                          label: 'Copy application ID',
                          description: app.applicationId,
                          icon: Copy,
                          onSelect: () => void navigator.clipboard?.writeText(app.applicationId),
                        },
                      ]}
                    />
                  </div>
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
