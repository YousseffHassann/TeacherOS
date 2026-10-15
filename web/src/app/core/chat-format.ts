import { I18n } from './i18n';

/**
 * Dates as a messenger shows them, in the UI language. Built here rather than with DatePipe,
 * whose only locale is en-US: its "10/14/26, 1:31 PM" comes out scrambled inside Arabic text.
 * Arabic keeps Latin digits, like every other number in the app.
 */
function locale(i18n: I18n): string {
  return i18n.lang() === 'ar' ? 'ar-EG-u-nu-latn' : 'en-US';
}

/** Calendar days between the message's day and today (0 = today), in local time. */
function daysAgo(at: Date, now: Date): number {
  const day = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  return Math.round((day(now) - day(at)) / 86_400_000);
}

/** "1:31 PM" / "1:31 م" — the stamp inside a bubble. */
export function chatTime(iso: string, i18n: I18n): string {
  return new Date(iso).toLocaleTimeString(locale(i18n), { hour: 'numeric', minute: '2-digit' });
}

/** Separator above a day's first message: Today, Yesterday, a weekday this week, else the date. */
export function chatDay(iso: string, i18n: I18n, now = new Date()): string {
  const at = new Date(iso);
  const ago = daysAgo(at, now);
  if (ago === 0) return i18n.t('chat.today');
  if (ago === 1) return i18n.t('chat.yesterday');
  if (ago > 1 && ago < 7) return at.toLocaleDateString(locale(i18n), { weekday: 'long' });
  return at.toLocaleDateString(locale(i18n), {
    day: 'numeric', month: 'long',
    ...(at.getFullYear() === now.getFullYear() ? {} : { year: 'numeric' }),
  });
}

/** The inbox row's stamp: a time today, then Yesterday, then a short date. */
export function chatListStamp(iso: string, i18n: I18n, now = new Date()): string {
  const at = new Date(iso);
  const ago = daysAgo(at, now);
  if (ago === 0) return chatTime(iso, i18n);
  if (ago === 1) return i18n.t('chat.yesterday');
  return at.toLocaleDateString(locale(i18n), {
    day: 'numeric', month: 'short',
    ...(at.getFullYear() === now.getFullYear() ? {} : { year: '2-digit' }),
  });
}

export function sameDay(a: string, b: string): boolean {
  return daysAgo(new Date(a), new Date(b)) === 0;
}

/** First letter of a name, for its avatar. */
export function initialOf(name: string): string {
  return Array.from(name.trim())[0]?.toUpperCase() ?? '?';
}

/** A stable hue per person, so each avatar keeps its colour. */
export function hueOf(key: string): number {
  let hash = 0;
  for (const char of key) hash = (hash * 31 + char.charCodeAt(0)) | 0;
  return Math.abs(hash) % 360;
}
