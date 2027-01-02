import { Download, File } from 'lucide-react'
import { Banner } from '@/components/shared/Banner'
import { SectionCard } from '@/components/shared/SectionCard'
import { Button } from '@/components/ui/button'
import { useAction } from '@/hooks/useAction'
import { downloadApplicationDocument } from '../services/applicationsApi'
import type { ApplicationDetail } from '../types'

/**
 * "Documents": every file the applicant attached (NIC copy, and licence for drivers), each one
 * downloadable. Customers attach none.
 */
export function DocumentsCard({ application }: { application: ApplicationDetail }) {
  const download = useAction(downloadApplicationDocument)
  const count = application.documents.length

  return (
    <SectionCard title="Documents" subtitle={count === 1 ? '1 file attached' : `${count} files attached`}>
      <ul className="flex flex-col gap-2.5 px-5 py-4">
        {application.documents.map((doc) => (
          <li key={doc.documentId} className="flex items-center gap-3 rounded-[10px] border px-3 py-2.5">
            <span className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-secondary text-muted-foreground">
              <File className="size-4" aria-hidden />
            </span>
            <div className="flex min-w-0 flex-1 flex-col">
              <span className="truncate text-[13px] font-medium">{doc.name}</span>
              <span className="text-xs text-muted-foreground">{doc.meta}</span>
            </div>
            <Button
              type="button"
              variant="outline"
              size="sm"
              aria-label={`Download ${doc.name}`}
              disabled={download.pending}
              onClick={() => void download.run(application.id, doc.documentId, doc.name)}
            >
              <Download className="size-4" aria-hidden />
              Download
            </Button>
          </li>
        ))}
        {count === 0 && <li className="text-[13px] text-muted-foreground">No documents were attached to this application.</li>}
        {download.error && (
          <li>
            <Banner tone="danger" title="Couldn’t download the document" message={download.error.message} />
          </li>
        )}
      </ul>
    </SectionCard>
  )
}
