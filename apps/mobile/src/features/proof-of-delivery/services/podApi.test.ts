import type { AxiosProgressEvent } from 'axios';
import { ImageManipulator } from 'expo-image-manipulator';

import { TripCancelledError } from '@/features/trips';
import { ApiError, apiClient } from '@/services/apiClient';

import type { PodPhoto, PodSubmission } from '../types';
import { submitProofOfDelivery } from './podApi';

/** Records the parts, because Node's FormData can't hold React Native's { uri, name, type } files. */
class RecordingFormData {
  parts: [string, unknown][] = [];
  append(name: string, value: unknown) {
    this.parts.push([name, value]);
  }
}

const realFormData = globalThis.FormData;
beforeEach(() => {
  globalThis.FormData = RecordingFormData as unknown as typeof FormData;
});
afterEach(() => {
  globalThis.FormData = realFormData;
  jest.restoreAllMocks();
});

function photo(name: string, width: number, height: number): PodPhoto {
  return {
    id: name,
    uri: `file:///photos/${name}`,
    width,
    height,
    mimeType: 'image/heic',
    fileSizeBytes: 4_000_000,
    capturedAt: '2026-12-12T06:00:00.000Z',
    source: 'camera',
  };
}

const SIGNATURE = { paths: ['M10 10 L60 40'], padWidth: 320, padHeight: 160, signedAt: '2026-12-12T06:01:00.000Z' };

function submission(changes: Partial<PodSubmission> = {}): PodSubmission {
  return {
    tripId: 'TRP-2208',
    recipientName: 'Pradeep Kumara',
    cargoCondition: 'Some missing',
    photos: [],
    signature: null,
    submittedAt: '2026-12-12T06:02:00.000Z',
    ...changes,
  };
}

const CREATED = { data: { id: 'pod-1', tripNumber: 'TRP-2208', submittedAt: '2026-12-12T06:02:05Z' } };

function mockPost() {
  return jest.spyOn(apiClient, 'post');
}

describe('submitProofOfDelivery', () => {
  it('sends the fields, the signature as JSON and the photos as compressed JPEGs in upload order', async () => {
    const post = mockPost().mockResolvedValue(CREATED);

    const result = await submitProofOfDelivery(
      submission({
        notes: 'Two cartons short',
        signature: SIGNATURE,
        photos: [photo('wide.heic', 4032, 3024), photo('tall.jpg', 3024, 4032), photo('small.png', 800, 600)],
      }),
    );

    const [url, form, config] = post.mock.calls[0];
    expect(url).toBe('/trips/TRP-2208/proof-of-delivery');
    expect((form as unknown as RecordingFormData).parts).toEqual([
      ['recipientName', 'Pradeep Kumara'],
      ['cargoCondition', 'some-missing'],
      ['notes', 'Two cartons short'],
      ['signature', JSON.stringify(SIGNATURE)],
      ['photos', { uri: 'file:///photos/wide-compressed.jpg', name: 'delivery-photo-1.jpg', type: 'image/jpeg' }],
      ['photos', { uri: 'file:///photos/tall-compressed.jpg', name: 'delivery-photo-2.jpg', type: 'image/jpeg' }],
      ['photos', { uri: 'file:///photos/small-compressed.jpg', name: 'delivery-photo-3.jpg', type: 'image/jpeg' }],
    ]);
    expect(config?.headers).toEqual({ 'Content-Type': 'multipart/form-data' });
    expect(result).toEqual({ podId: 'pod-1', tripId: 'TRP-2208', submittedAt: '2026-12-12T06:02:05Z', tripStatus: 'Delivered' });

    // The long side is scaled to 1600 px; a small photo is only re-encoded.
    const resizes = jest.mocked(ImageManipulator.manipulate).mock.results.map((r) => r.value.resize.mock.calls);
    expect(resizes).toEqual([[[{ width: 1600 }]], [[{ height: 1600 }]], []]);
  });

  it('sends the pad size as whole numbers, because the API rejects fractional ones', async () => {
    const post = mockPost().mockResolvedValue(CREATED);

    await submitProofOfDelivery(submission({ signature: { ...SIGNATURE, padWidth: 331.43, padHeight: 160.57 } }));

    const parts = (post.mock.calls[0][1] as unknown as RecordingFormData).parts;
    expect(parts).toContainEqual(['signature', JSON.stringify({ ...SIGNATURE, padWidth: 331, padHeight: 161 })]);
  });

  it('leaves out notes and signature when there are none', async () => {
    const post = mockPost().mockResolvedValue(CREATED);

    await submitProofOfDelivery(submission());

    expect((post.mock.calls[0][1] as unknown as RecordingFormData).parts).toEqual([
      ['recipientName', 'Pradeep Kumara'],
      ['cargoCondition', 'some-missing'],
    ]);
  });

  it('reports the upload progress', async () => {
    mockPost().mockImplementation(async (_url, _form, config) => {
      config?.onUploadProgress?.({ loaded: 250, total: 1000 } as AxiosProgressEvent);
      config?.onUploadProgress?.({ loaded: 1000, total: 1000 } as AxiosProgressEvent);
      return CREATED;
    });
    const progress: number[] = [];

    await submitProofOfDelivery(submission(), (fraction) => progress.push(fraction));

    expect(progress).toEqual([0.25, 1]);
  });

  it('counts "already submitted" as success, because only the first answer was lost', async () => {
    mockPost().mockRejectedValue(new ApiError('Already sent.', 409, 'trips.proof_of_delivery_exists'));

    await expect(submitProofOfDelivery(submission())).resolves.toMatchObject({ tripId: 'TRP-2208', tripStatus: 'Delivered' });
  });

  it('turns a cancelled trip into TripCancelledError', async () => {
    mockPost().mockRejectedValue(new ApiError('Cancelled.', 409, 'trips.cancelled'));

    await expect(submitProofOfDelivery(submission())).rejects.toBeInstanceOf(TripCancelledError);
  });

  it.each([
    ['trips.storage_unavailable', 503, 'Photos can’t be saved right now. Try again later, or remove the photos and send it without them.'],
    ['trips.invalid_step', 409, 'This trip isn’t waiting for a proof of delivery any more. Go back and open the trip again.'],
    // The server names the bad photo, so its own message is kept.
    ['trips.invalid_photo', 400, 'Photo 2 isn’t a JPEG, PNG or WebP image.'],
  ])('shows a message the driver understands for %s', async (code, status, message) => {
    mockPost().mockRejectedValue(new ApiError('Photo 2 isn’t a JPEG, PNG or WebP image.', status, code));

    await expect(submitProofOfDelivery(submission())).rejects.toMatchObject({ message, code });
  });
});
