import { apiClient } from '@/services/apiClient';

import { getProfile, submitLicenceRenewal } from './profileService';

// jest.setup.ts swaps the profile service for its mock; this file tests the real one.
jest.unmock('@/features/profile/services/profileService');
jest.mock('@/services/apiClient', () => ({
  ...jest.requireActual('@/services/apiClient'),
  apiClient: { get: jest.fn(), post: jest.fn() },
}));

const get = jest.mocked(apiClient.get);
const post = jest.mocked(apiClient.post);

const apiProfile = {
  userId: 'usr-1',
  fullName: 'Kasun Perera',
  email: 'driver@fleetsync.local',
  phone: '077 302 6618',
  isActive: true,
  licenceClass: 'heavy',
  licenceExpiry: '2028-08-14',
  licenceNumber: null,
  address: null,
  memberSince: null,
  lastSignInAt: null,
};

function respond(requests: unknown[]) {
  get.mockImplementation(async (url: string) => ({
    data: url === '/trips/driver/profile' ? apiProfile : requests,
  }));
}

describe('getProfile', () => {
  it('combines the driver profile with the change requests, keeping draft fields null', async () => {
    respond([{ id: 'c1', field: 'phone', newValue: '0771112222', status: 'approved', requestedAt: '2026-10-15T05:00:00Z' }]);

    const profile = await getProfile('usr-1');

    expect(profile).toMatchObject({
      mobile: '077 302 6618',
      address: null,
      status: 'Active',
      memberSince: null,
      lastSignInAt: null,
      licence: { number: null, className: 'Heavy vehicle', expiresOn: '2028-08-14' },
      pendingRenewal: null,
      changeRequests: [{ id: 'c1', title: 'Mobile number change', status: 'Approved' }],
    });
  });

  it('shows a pending licence-expiry request as the renewal under review', async () => {
    respond([
      { id: 'c2', field: 'licence-expiry', newValue: '2034-11-18', status: 'pending', requestedAt: '2026-12-10T05:00:00Z' },
    ]);

    const profile = await getProfile('usr-1');

    expect(profile.pendingRenewal).toEqual({ sentAt: '2026-12-10T05:00:00Z', newExpiresOn: '2034-11-18' });
  });
});

it('submitLicenceRenewal sends the new expiry as a profile change request', async () => {
  post.mockResolvedValueOnce({ data: {} });

  await submitLicenceRenewal('usr-1', { photos: [], newExpiresOn: '2034-11-18' });

  expect(post).toHaveBeenCalledWith('/auth/profile-change-requests', { field: 'licence-expiry', newValue: '2034-11-18' });
});
