// Bangladesh is permanently UTC+6 (no DST). Every conversion here is based on
// absolute instants / explicit wall-clock components, never on the browser's timezone.

export const DHAKA_OFFSET_MS = 6 * 60 * 60 * 1000

/** Format a UTC instant as a Dhaka wall-clock string (YYYY-MM-DD HH:mm). */
export function bdTime(iso) {
  if (!iso) return '-'
  return new Date(new Date(iso).getTime() + DHAKA_OFFSET_MS)
    .toISOString().slice(0, 16).replace('T', ' ')
}

/** Today's date in Dhaka — NOT the browser's or the server's UTC date. */
export function dhakaToday() {
  return new Date(Date.now() + DHAKA_OFFSET_MS).toISOString().slice(0, 10)
}

/**
 * A `<input type="datetime-local">` typed by a cashier is a Dhaka wall-clock
 * value, not a browser-local instant. Parse its components explicitly, then
 * convert UTC+6 -> UTC.
 */
export function dhakaLocalToUtc(value) {
  if (!value) return undefined
  const [datePart, timePart = '00:00'] = value.split('T')
  const [y, m, d] = datePart.split('-').map(Number)
  const [hh = 0, mm = 0] = timePart.split(':').map(Number)
  return new Date(Date.UTC(y, m - 1, d, hh - 6, mm)).toISOString()
}
