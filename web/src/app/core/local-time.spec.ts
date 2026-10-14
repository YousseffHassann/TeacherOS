import { toLocalInput } from './local-time';

describe('toLocalInput', () => {
  it('shows the instant in local time, the way the date picker reads it back', () => {
    const utc = '2026-10-14T09:30:00Z';
    const local = toLocalInput(utc)!;

    expect(local).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/);
    // The form saves with new Date(value).toISOString(): an untouched date keeps its instant.
    expect(new Date(local).toISOString()).toBe('2026-10-14T09:30:00.000Z');
  });

  it('leaves an unset date empty', () => {
    expect(toLocalInput(null)).toBeNull();
    expect(toLocalInput(undefined)).toBeNull();
  });
});
