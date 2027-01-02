import { SectionCard } from '@/components/shared/SectionCard'
import type { ApplicationDetail } from '../types'
import { DetailField } from './DetailField'

/** "Applicant details": what the applicant typed into the application form. */
export function ApplicantDetailsCard({ application: a }: { application: ApplicationDetail }) {
  return (
    <SectionCard title="Applicant details" subtitle="From the application form">
      <dl className="grid gap-x-6 gap-y-4 px-5 py-4 sm:grid-cols-2">
        {a.company ? (
          // Customers apply for their company: the person is the company's primary contact.
          <>
            <DetailField label="Company name">{a.company.name}</DetailField>
            <DetailField label="Business registration no." mono>
              {a.company.brNumber}
            </DetailField>
            <DetailField label="Primary contact">{a.fullName}</DetailField>
          </>
        ) : (
          <>
            <DetailField label="Full name">{a.fullName}</DetailField>
            <DetailField label="NIC number" mono>
              {a.nic ?? '—'}
            </DetailField>
          </>
        )}
        <DetailField label="Email">{a.email}</DetailField>
        <DetailField label="Mobile" mono>
          {a.mobile}
        </DetailField>
        {a.company && <DetailField label="Billing address">{a.address ?? '—'}</DetailField>}
        <DetailField label="Date applied">{a.submittedAt}</DetailField>
      </dl>
    </SectionCard>
  )
}
