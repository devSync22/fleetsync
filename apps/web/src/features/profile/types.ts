/**
 * The details a user can ask to change. Only what the Auth module stores: office phone, address and employee ID
 * were removed from the design's form (DI-49 has no employee IDs; address isn't collected, DI-39).
 */
export type ProfileDetails = {
  fullName: string
  workEmail: string
  mobile: string
}

export type ProfileField = keyof ProfileDetails

export type Profile = {
  initials: string
  roleLabel: string
  /** "21 Oct 2026". */
  memberSince: string
  details: ProfileDetails
}

export type ChangeRequest = {
  id: string
  field: ProfileField
  newValue: string
  status: 'pending-review' | 'approved' | 'rejected'
  /** e.g. "Sent 8 Oct", "Approved 9 Oct" or "Rejected 9 Oct: the reason". */
  note: string
}

export type SignInEvent = {
  id: string
  when: string
  description: string
  outcome: 'success' | 'wrong-password' | 'password-changed'
}

export type Security = {
  /** "21 Oct 2026, 08:00", or "never" while the first password is still in use. */
  passwordLastChanged: string
  /** "Today, 10:42", or "never". */
  lastSignIn: string
  signIns: SignInEvent[]
}

export type ProfileOverview = {
  profile: Profile
  changeRequests: ChangeRequest[]
  security: Security
}

/** Roles whose web layout has a Profile & settings page; picks the page's paths and copy. */
export type ProfileRole = 'coordinator' | 'admin'
