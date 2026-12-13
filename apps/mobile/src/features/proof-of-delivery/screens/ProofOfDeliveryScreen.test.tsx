import { act, fireEvent, render, screen } from '@testing-library/react-native';
import type { AxiosProgressEvent, AxiosRequestConfig } from 'axios';
import { router, useLocalSearchParams } from 'expo-router';

import { completeTripHref } from '@/features/trips';

import { resetTripMocks, saveMockTripUpdate } from '@/features/trips/mocks/tripMocks';
import { ApiError, apiClient } from '@/services/apiClient';

import { clearPodDraft } from '../podDraftStore';
import { ProofOfDeliveryScreen } from './ProofOfDeliveryScreen';

const TRIP_ID = 'TRP-2208';

async function renderProofOfDelivery() {
  jest.mocked(useLocalSearchParams).mockReturnValue({ tripId: TRIP_ID });
  await render(<ProofOfDeliveryScreen />);
  return screen.findByRole('button', { name: 'Continue' });
}

beforeEach(() => {
  jest.useFakeTimers({ now: new Date(2026, 10, 16, 10, 30) });
  resetTripMocks();
  clearPodDraft(TRIP_ID);
  // Cargo picked up: proof of delivery is the next step.
  saveMockTripUpdate(TRIP_ID, { status: 'Picked up', startOdometerKm: 84_215 });
});

afterEach(() => {
  jest.useRealTimers();
  jest.restoreAllMocks();
});

describe('Proof of delivery', () => {
  it('disables Continue while "Received by" is empty', async () => {
    const continueButton = await renderProofOfDelivery();
    await fireEvent.changeText(screen.getByLabelText('Received by'), '');

    expect(continueButton).toBeDisabled();
    expect(screen.getByText('Enter who received the cargo to continue.')).toBeOnTheScreen();
  });

  it('shows the name error after leaving the field empty', async () => {
    await renderProofOfDelivery();
    const name = screen.getByLabelText('Received by');
    await fireEvent.changeText(name, ' ');
    await fireEvent(name, 'blur');

    expect(screen.getByText('Enter the name of the person who received the cargo.')).toBeOnTheScreen();
  });

  it('enables Continue once the receiver’s name is filled in (photos and signature are optional)', async () => {
    const continueButton = await renderProofOfDelivery();
    await fireEvent.changeText(screen.getByLabelText('Received by'), '');
    expect(continueButton).toBeDisabled();

    await fireEvent.changeText(screen.getByLabelText('Received by'), 'Pradeep Kumara · Store keeper');
    expect(continueButton).toBeEnabled();
  });

  it('shows the upload progress with Continue disabled, then opens Complete trip', async () => {
    let config: AxiosRequestConfig | undefined;
    let answer: (value: unknown) => void = () => {};
    jest.spyOn(apiClient, 'post').mockImplementation((_url, _form, requestConfig) => {
      config = requestConfig;
      return new Promise((resolve) => (answer = resolve));
    });
    const continueButton = await renderProofOfDelivery();

    await fireEvent.press(continueButton);
    await act(async () => config?.onUploadProgress?.({ loaded: 45, total: 100 } as AxiosProgressEvent));

    expect(await screen.findByText('Sending the proof of delivery… 45%')).toBeOnTheScreen();
    expect(screen.getByRole('button', { busy: true })).toBeDisabled();

    await act(async () => answer({ data: { id: 'pod-1', tripNumber: TRIP_ID, submittedAt: '2026-11-16T05:00:00Z' } }));
    expect(router.replace).toHaveBeenCalledWith(completeTripHref(TRIP_ID));
  });

  it('shows the message for the error code and keeps what was entered', async () => {
    jest.spyOn(apiClient, 'post').mockRejectedValue(new ApiError('Storage is down.', 503, 'trips.storage_unavailable'));
    const continueButton = await renderProofOfDelivery();
    await fireEvent.changeText(screen.getByLabelText('Received by'), 'Pradeep Kumara · Store keeper');

    await fireEvent.press(continueButton);

    expect(
      await screen.findByText(
        'Photos can’t be saved right now. Try again later, or remove the photos and send it without them. Nothing you entered was lost.',
      ),
    ).toBeOnTheScreen();
    expect(screen.getByRole('button', { name: 'Try again' })).toBeEnabled();
    expect(screen.getByLabelText('Received by')).toHaveDisplayValue('Pradeep Kumara · Store keeper');
    expect(router.replace).not.toHaveBeenCalled();
  });
});
