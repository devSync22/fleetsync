import { CircleCheck, TriangleAlert } from 'lucide-react'
import { SectionCard } from '@/components/shared/SectionCard'
import { formatDate } from '@/lib/utils'
import { licenceClassLabels } from '../labels'
import { expiryProblem } from '../licenceRules'
import type { LicenceDetails } from '../types'
import { DetailField } from './DetailField'

/**
 * "Driving licence" (driver applicants): the licence details the driver typed into the form.
 * Read-only: check them against the licence copy under Documents. A licence that has expired or
 * runs out within 6 months is flagged, but doesn't block approval.
 */
export function DrivingLicenceCard({ licence }: { licence: LicenceDetails }) {
  const problem = licence.licenceExpiry ? expiryProblem(licence.licenceExpiry) : null

  return (
    <SectionCard title="Driving licence" subtitle="Entered by the applicant · compare with the licence copy under Documents">
      <dl className="grid gap-x-6 gap-y-4 px-5 py-4 sm:grid-cols-3">
        <DetailField label="Licence number" mono>
          {licence.licenceNumber ?? '—'}
        </DetailField>
        <DetailField label="Licence class">{licence.licenceClass ? licenceClassLabels[licence.licenceClass] : '—'}</DetailField>
        <DetailField label="Expiry date" mono>
          {licence.licenceExpiry ? formatDate(licence.licenceExpiry) : 'Not given'}
        </DetailField>
      </dl>
      {licence.licenceExpiry && (
        <p className="flex items-center gap-1.5 border-t px-5 py-3 text-xs">
          {problem ? (
            <>
              <TriangleAlert className="size-3.5 text-pending" aria-hidden />
              <span className="text-pending">{problem}</span>
            </>
          ) : (
            <>
              <CircleCheck className="size-3.5 text-success" aria-hidden />
              <span className="text-muted-foreground">Valid for more than 6 months</span>
            </>
          )}
        </p>
      )}
    </SectionCard>
  )
}
