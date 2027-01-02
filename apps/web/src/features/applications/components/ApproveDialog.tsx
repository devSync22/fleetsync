import { X } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { InfoNote } from '@/components/shared/InfoNote'
import { Button } from '@/components/ui/button'
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogTitle } from '@/components/ui/dialog'
import { useAction } from '@/hooks/useAction'
import { requestedRoleLabels } from '../labels'
import { approveApplication } from '../services/applicationsApi'
import type { ApplicationDetail } from '../types'

type ApproveDialogProps = {
  application: ApplicationDetail
  onClose: () => void
  onApproved: (application: ApplicationDetail) => void
}

/**
 * "Approve application": confirms the decision and says what happens next.
 *
 * The Figma frame (90:1892) also lets the admin change the role, pick a depot, choose the sign-in
 * method and edit the work email. The API's approve takes no input yet (the account always gets the
 * requested role and the applicant's own email), so those controls are left out until it does.
 */
export function ApproveDialog({ application: a, onClose, onApproved }: ApproveDialogProps) {
  const { run, pending, error } = useAction(approveApplication)
  const isCustomer = a.requestedRole === 'customer'
  // The API refuses customers who haven't opened their verification link yet.
  const blocked = isCustomer && !a.emailVerified

  async function confirm() {
    const approved = await run(a.id)
    if (approved) onApproved(approved)
  }

  return (
    <Dialog open onOpenChange={(open) => !open && !pending && onClose()}>
      <DialogContent className="max-w-[540px]">
        <div className="flex items-start justify-between gap-4 border-b px-6 pt-6 pb-4">
          <div className="flex flex-col gap-1">
            <DialogTitle className="text-xl">Approve application</DialogTitle>
            <DialogDescription>
              {a.name} · <span className="font-mono">{a.applicationId}</span>
            </DialogDescription>
          </div>
          <DialogClose aria-label="Close" className="rounded-md p-1 text-muted-foreground hover:bg-secondary">
            <X className="size-5" aria-hidden />
          </DialogClose>
        </div>

        <div className="flex flex-col gap-4 px-6 py-5">
          <p className="text-[13px]">
            {a.name} will get a <span className="font-medium">{requestedRoleLabels[a.requestedRole]}</span> account with the email{' '}
            <span className="font-medium">{a.email}</span>.
          </p>
          {blocked ? (
            <Banner
              tone="pending"
              title="Email not verified yet"
              message="Customers must open the verification link we emailed them before their account can be approved."
            />
          ) : (
            <InfoNote>
              {isCustomer
                ? 'The account is created now. They sign in with the password they chose when they registered.'
                : 'We email them a link to set their password. The account is created when they do.'}
            </InfoNote>
          )}
          {error && <Banner tone="danger" title="Couldn’t approve the application" message={error.message} />}
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" onClick={onClose} disabled={pending}>
            Cancel
          </Button>
          <Button type="button" onClick={confirm} disabled={pending || blocked}>
            {pending ? 'Approving…' : 'Approve'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
