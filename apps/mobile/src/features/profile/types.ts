import type { PickedPhoto } from '@/hooks/usePhotoPicker';

export type ChangeRequestStatus = 'Pending' | 'Approved' | 'Rejected';

/** A row under "My change requests". */
export type ChangeRequest = {
  id: string;
  /** "Mobile number change", "Licence renewal". */
  title: string;
  /** ISO date the request was sent. */
  sentAt: string;
  status: ChangeRequestStatus;
};

/** Set by the Fleet Administrator. Dates are "YYYY-MM-DD". Null = not available yet (shown as such). */
export type DriverLicence = {
  /** Draft until the driver-profile contract exists (DI-39). */
  number: string | null;
  /** "Heavy vehicle". */
  className: string;
  /** Null when it was never recorded. */
  expiresOn: string | null;
};

/**
 * Driver details shown on Profile, on top of the signed-in user (name, staff ID, email, depot).
 * No vehicle: a driver's vehicle comes from each trip assignment.
 * Null fields aren't provided by the API yet (DI-39); the screen shows "Not available yet".
 */
export type DriverProfile = {
  userId: string;
  mobile: string | null;
  address: string | null;
  /** Account status badge — "Active". */
  status: string;
  /** ISO date the driver joined ("Since Mar 2023"). */
  memberSince: string | null;
  licence: DriverLicence;
  /** A renewed licence waiting for a Fleet Administrator, or null. */
  pendingRenewal: { sentAt: string; newExpiresOn: string } | null;
  changeRequests: ChangeRequest[];
  /** ISO date-time of the last sign-in. */
  lastSignInAt: string | null;
};

export type LicenceRenewalInput = {
  /** Front, then back. */
  photos: PickedPhoto[];
  /** "YYYY-MM-DD". */
  newExpiresOn: string;
};
