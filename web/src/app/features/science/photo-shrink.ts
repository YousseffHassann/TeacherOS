/** Longest side, in pixels, a photo goes up at — plenty to read handwriting at full zoom. */
export const MAX_PHOTO_SIDE = 2000;

/** A photo this small, already in a format the server stores, is uploaded untouched. */
const SMALL_ENOUGH_BYTES = 1024 * 1024;

/** The formats the server stores, with the extension it checks each one by. */
const EXTENSIONS: Record<string, string> = { 'image/jpeg': '.jpg', 'image/png': '.png', 'image/webp': '.webp' };

/** The size of a width×height picture scaled so its longer side is at most `maxSide` (never enlarged). */
export function fitWithin(width: number, height: number, maxSide: number): { width: number; height: number } {
  const scale = Math.min(1, maxSide / Math.max(width, height, 1));
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
}

/**
 * Gets a picked photo ready to upload. A phone camera produces 5–12 MB pictures — past the
 * server's 5 MB cap and slow over mobile data — so anything large (or in a format the server
 * does not store) is redrawn at most {@link MAX_PHOTO_SIDE} pixels on its longer side and saved
 * as a JPEG; a small JPG / PNG / WebP passes through as it is. Rejects when the file is not a
 * picture this browser can read.
 */
export async function preparePhoto(file: File): Promise<File> {
  const extension = EXTENSIONS[file.type];
  if (extension && file.size <= SMALL_ENOUGH_BYTES) return renamed(file, file.name, extension, file.type);

  const image = await decode(file);
  const { width, height } = fitWithin(image.naturalWidth, image.naturalHeight, MAX_PHOTO_SIDE);
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext('2d');
  if (!context) throw new Error('No canvas to resize the photo on.');
  // JPEG has no transparency: a see-through PNG would otherwise come out black.
  context.fillStyle = '#fff';
  context.fillRect(0, 0, width, height);
  context.drawImage(image, 0, 0, width, height);

  const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.85));
  if (!blob) throw new Error('The photo could not be encoded.');
  return renamed(blob, file.name, '.jpg', 'image/jpeg');
}

/** The server trusts the extension (and then checks the bytes against it), so it always matches the content. */
function renamed(content: Blob, name: string, extension: string, type: string): File {
  const base = name.replace(/\.[^./\\]*$/, '') || 'photo';
  return new File([content], base + extension, { type });
}

function decode(file: File): Promise<HTMLImageElement> {
  return new Promise<HTMLImageElement>((resolve, reject) => {
    const url = URL.createObjectURL(file);
    const image = new Image();
    image.onload = () => {
      URL.revokeObjectURL(url);
      resolve(image);
    };
    image.onerror = () => {
      URL.revokeObjectURL(url);
      reject(new Error('Not a readable image.'));
    };
    image.src = url;
  });
}
