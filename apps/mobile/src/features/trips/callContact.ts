import { Linking } from 'react-native';

/** Opens the phone dialer; ignored without a number or if the device can't place calls (e.g. a simulator). */
export function callContact(phone: string) {
  if (!phone) return;
  Linking.openURL(`tel:${phone}`).catch(() => undefined);
}
