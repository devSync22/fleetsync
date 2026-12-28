import { ApiError } from '@/services/apiClient';

/** The trip ID doesn't exist or isn't assigned to this driver (API 404 `trips.not_found`). */
export class TripNotFoundError extends ApiError {
  constructor() {
    super('This trip doesn’t exist or isn’t assigned to you.', 404, 'trips.not_found');
    this.name = 'TripNotFoundError';
  }
}

/** The coordinator cancelled the trip; no further actions are allowed. */
export class TripCancelledError extends ApiError {
  constructor() {
    super('The coordinator cancelled this trip.', 409, 'trips.cancelled');
    this.name = 'TripCancelledError';
  }
}
