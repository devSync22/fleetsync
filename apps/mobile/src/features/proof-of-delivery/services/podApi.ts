import { TripCancelledError, TripNotFoundError } from '@/features/trips';
import { ApiError, apiClient } from '@/services/apiClient';
import { compressPhoto, PHOTO_UPLOAD_TIMEOUT_MS } from '@/services/photoUpload';

import type { CargoCondition, PodSubmission, PodSubmissionResult } from '../types';

/**
 * Proof-of-delivery service: POST /trips/{tripNumber}/proof-of-delivery as multipart (KAN-317) —
 * photos as files, the signature as JSON strokes, the rest as fields. The backend marks the trip Delivered.
 */

const CARGO_CONDITION_VALUES: Record<CargoCondition, string> = {
  'All received': 'all-received',
  'Some missing': 'some-missing',
  Damaged: 'damaged',
};

/** What the driver sees for each `errorCode`; codes not listed show the server's own message. */
const ERROR_MESSAGES: Record<string, string> = {
  'trips.invalid_step': 'This trip isn’t waiting for a proof of delivery any more. Go back and open the trip again.',
  'trips.storage_unavailable': 'Photos can’t be saved right now. Try again later, or remove the photos and send it without them.',
};

type ApiProofOfDelivery = { id: string; tripNumber: string; submittedAt: string };

function toError(error: unknown): unknown {
  if (!(error instanceof ApiError)) return error;
  if (error.code === 'trips.cancelled') return new TripCancelledError();
  if (error.code === 'trips.not_found') return new TripNotFoundError();
  const message = error.code ? ERROR_MESSAGES[error.code] : undefined;
  return message ? new ApiError(message, error.status, error.code, error.extensions) : error;
}

/**
 * Sends the proof of delivery. `onProgress` gets the share uploaded so far (0–1).
 * A 409 "already submitted" counts as success: the first attempt reached the server, only its answer was lost.
 */
export async function submitProofOfDelivery(
  submission: PodSubmission,
  onProgress?: (fraction: number) => void,
): Promise<PodSubmissionResult> {
  const photos = await Promise.all(submission.photos.map((photo, index) => compressPhoto(photo, `delivery-photo-${index + 1}.jpg`)));

  const form = new FormData();
  form.append('recipientName', submission.recipientName);
  form.append('cargoCondition', CARGO_CONDITION_VALUES[submission.cargoCondition]);
  if (submission.notes) form.append('notes', submission.notes);
  if (submission.signature) {
    // Layout sizes are fractional on Android; the API reads the pad size as whole numbers.
    const { padWidth, padHeight } = submission.signature;
    form.append('signature', JSON.stringify({ ...submission.signature, padWidth: Math.round(padWidth), padHeight: Math.round(padHeight) }));
  }
  // React Native uploads a { uri, name, type } part as the file at that URI.
  photos.forEach((photo) => form.append('photos', photo as unknown as Blob));

  try {
    const { data } = await apiClient.post<ApiProofOfDelivery>(
      `/trips/${encodeURIComponent(submission.tripId)}/proof-of-delivery`,
      form,
      {
        // Replaces the client's JSON default; React Native adds the boundary.
        headers: { 'Content-Type': 'multipart/form-data' },
        timeout: PHOTO_UPLOAD_TIMEOUT_MS,
        onUploadProgress: (event) => {
          if (event.total) onProgress?.(Math.min(event.loaded / event.total, 1));
        },
      },
    );
    return { podId: data.id, tripId: data.tripNumber, submittedAt: data.submittedAt, tripStatus: 'Delivered' };
  } catch (error) {
    if (error instanceof ApiError && error.code === 'trips.proof_of_delivery_exists') {
      return { podId: '', tripId: submission.tripId, submittedAt: submission.submittedAt, tripStatus: 'Delivered' };
    }
    throw toError(error);
  }
}
