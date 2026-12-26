/**
 * The instant a `datetime-local` field means where the user is. Its value has no time zone, so sent as it is the
 * API would read it in the server's. Null when the field is empty.
 */
export function localDateTimeToIso(value: string): string | null {
  return value ? new Date(value).toISOString() : null;
}
