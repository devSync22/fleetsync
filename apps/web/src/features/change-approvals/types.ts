export type ChangeRequestStatus = 'pending' | 'approved' | 'rejected'

/** One changed field: the value on the profile now and the value the user asked for. */
export type FieldChange = { field: string; current: string; proposed: string; mono?: boolean }

/**
 * A profile change request. The API has one field per request; `changes` is a list so a card can
 * show several fields if the API ever groups them.
 */
export type ChangeRequest = {
  /** The API id (a GUID). Also the anchor for `?request=` links. */
  requestId: string
  userId: string
  userName: string
  userEmail: string
  /** "17 Oct 2026, 10:12" */
  submittedAt: string
  changes: FieldChange[]
  status: ChangeRequestStatus
  /** Approved / rejected: "19 Oct 2026, 14:05". */
  decidedAt: string | null
  /** Rejected: the reason sent to the user. */
  rejectReason: string | null
}

export type ChangeRequestsResult = {
  requests: ChangeRequest[]
  counts: Record<ChangeRequestStatus, number>
}
