import { apiClient } from '@/services/apiClient';

import type { ChangeRequest, ChangeRequestStatus, DriverProfile, LicenceRenewalInput } from '../types';

/**
 * Profile service on the FleetSync API:
 * - GET  /trips/driver/profile                      the driver's details (draft fields are null, DI-39)
 * - GET  /auth/profile-change-requests/mine         "My change requests" and a pending licence renewal
 * - POST /auth/profile-change-requests              send a renewed licence expiry for approval
 * Tests swap this file for `mocks/profileServiceMock.ts` (jest.setup.ts).
 */

/** DriverProfileResponse. */
type ApiProfile = {
  userId: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  isActive: boolean;
  licenceClass: 'light' | 'light-lorry' | 'heavy' | 'heavy-trailer';
  licenceExpiry: string | null;
  licenceNumber: string | null;
  address: string | null;
  memberSince: string | null;
  lastSignInAt: string | null;
};

/** ProfileChangeResponse (Auth module). */
type ApiChangeRequest = {
  id: string;
  field: 'full-name' | 'phone' | 'email' | 'licence-number' | 'licence-class' | 'licence-expiry';
  newValue: string;
  status: 'pending' | 'approved' | 'rejected';
  requestedAt: string;
};

const LICENCE_CLASSES: Record<ApiProfile['licenceClass'], string> = {
  light: 'Light vehicle',
  'light-lorry': 'Light lorry',
  heavy: 'Heavy vehicle',
  'heavy-trailer': 'Heavy vehicle with trailer',
};

const CHANGE_TITLES: Record<ApiChangeRequest['field'], string> = {
  'full-name': 'Name change',
  phone: 'Mobile number change',
  email: 'Email change',
  'licence-number': 'Licence number change',
  'licence-class': 'Licence class change',
  'licence-expiry': 'Licence renewal',
};

const CHANGE_STATUSES: Record<ApiChangeRequest['status'], ChangeRequestStatus> = {
  pending: 'Pending',
  approved: 'Approved',
  rejected: 'Rejected',
};

/** Maps the two API responses onto the screen's `DriverProfile`. */
export function toDriverProfile(api: ApiProfile, requests: ApiChangeRequest[]): DriverProfile {
  const renewal = requests.find((request) => request.field === 'licence-expiry' && request.status === 'pending');
  return {
    userId: api.userId,
    mobile: api.phone,
    address: api.address,
    status: api.isActive ? 'Active' : 'Inactive',
    memberSince: api.memberSince,
    licence: { number: api.licenceNumber, className: LICENCE_CLASSES[api.licenceClass], expiresOn: api.licenceExpiry },
    pendingRenewal: renewal ? { sentAt: renewal.requestedAt, newExpiresOn: renewal.newValue } : null,
    changeRequests: requests.map(
      (request): ChangeRequest => ({
        id: request.id,
        title: CHANGE_TITLES[request.field],
        sentAt: request.requestedAt,
        status: CHANGE_STATUSES[request.status],
      }),
    ),
    lastSignInAt: api.lastSignInAt,
  };
}

/** The signed-in driver's profile (`userId` is taken from the token by the API). */
export async function getProfile(_userId: string): Promise<DriverProfile> {
  const [profile, requests] = await Promise.all([
    apiClient.get<ApiProfile>('/trips/driver/profile'),
    apiClient.get<ApiChangeRequest[]>('/auth/profile-change-requests/mine'),
  ]);
  return toDriverProfile(profile.data, requests.data);
}

/**
 * Sends the renewed licence expiry for a Fleet Administrator to approve (on the web).
 * shortcut: photos are not uploaded; switch to the team's Document module upload when it exists.
 */
export async function submitLicenceRenewal(_userId: string, input: LicenceRenewalInput): Promise<void> {
  await apiClient.post('/auth/profile-change-requests', { field: 'licence-expiry', newValue: input.newExpiresOn });
}
