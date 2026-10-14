/**
 * A UTC timestamp from the API as a `datetime-local` input value, in the browser's time zone.
 * The inverse of `new Date(value).toISOString()`, which the forms save with, so a date the
 * teacher leaves untouched round-trips unchanged. (Slicing the ISO string instead shows UTC
 * wall-clock time as if it were local, and every save then shifts the date by the UTC offset.)
 */
export function toLocalInput(utc: string | null | undefined): string | null {
  if (!utc) return null;
  const at = new Date(utc);
  return new Date(at.getTime() - at.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}
