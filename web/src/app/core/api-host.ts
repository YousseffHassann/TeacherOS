import { environment } from '../../environments/environment';

/**
 * Turns an API-relative signed URL (`/api/v1/...?token=…`) into one an `<img>` can load.
 * The API hands out relative paths so the same JSON works behind a proxy and on a split
 * origin; this is the single place that knows where the API actually lives.
 */
export function absoluteApiUrl(path: string | null | undefined): string | null {
  if (!path) return null;
  return `${environment.apiUrl.replace(/\/api\/v1$/, '')}${path}`;
}
