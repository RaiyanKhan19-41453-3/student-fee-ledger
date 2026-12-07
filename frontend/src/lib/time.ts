// Bangladesh is permanently UTC+6 (no DST). Every conversion here is based on
// absolute instants / explicit wall-clock components, never on the browser timezone.

export const DHAKA_OFFSET_MS = 6 * 60 * 60 * 1000

/** Format a UTC instant as a Dhaka wall-clock string (YYYY-MM-DD HH:mm). */
export function bdTime(iso: string | null | undefined): string {
  if (!iso) return '-'
  return new Date(new Date(iso).getTime() + DHAKA_OFFSET_MS)
    .toISOString().slice(0, 16).replace('T', ' ')
}

/** Today's date in Dhaka - NOT the browser's or the server's UTC date. */
export function dhakaToday(): string {
  return new Date(Date.now() + DHAKA_OFFSET_MS).toISOString().slice(0, 10)
}

/**
 * A `<input type="datetime-local">` value is a Dhaka wall-clock time typed by
 * the cashier, not a browser-local instant. Convert UTC+6 -> UTC explicitly.
 */
export function dhakaLocalToUtc(value: string | undefined): string | undefined {
  if (!value) return undefined
  const [datePart, timePart = '00:00'] = value.split('T')
  const [y, m, d] = datePart.split('-').map(Number)
  const [hh = 0, mm = 0] = timePart.split(':').map(Number)
  return new Date(Date.UTC(y, m - 1, d, hh - 6, mm)).toISOString()
}
