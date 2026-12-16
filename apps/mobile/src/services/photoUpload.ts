import { ImageManipulator, SaveFormat } from 'expo-image-manipulator';

import type { PickedPhoto } from '@/hooks/usePhotoPicker';

/** Longest side sent to the server; enough to read a delivery note, and a few hundred KB as JPEG. */
const MAX_PHOTO_SIDE = 1600;
const JPEG_QUALITY = 0.7;

/** Uploads of three photos on a weak mobile connection need longer than the client's default 15 s. */
export const PHOTO_UPLOAD_TIMEOUT_MS = 120_000;

/**
 * Re-encodes a photo as JPEG (HEIC photos from iPhones included) and scales it down to MAX_PHOTO_SIDE.
 * Returns React Native's `{ uri, name, type }` file part, ready for `FormData.append`.
 */
export async function compressPhoto(photo: PickedPhoto, name: string) {
  const context = ImageManipulator.manipulate(photo.uri);
  if (Math.max(photo.width, photo.height) > MAX_PHOTO_SIDE) {
    context.resize(photo.width >= photo.height ? { width: MAX_PHOTO_SIDE } : { height: MAX_PHOTO_SIDE });
  }
  const image = await context.renderAsync();
  const { uri } = await image.saveAsync({ compress: JPEG_QUALITY, format: SaveFormat.JPEG });
  return { uri, name, type: 'image/jpeg' };
}
