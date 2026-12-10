/**
 * Sizes and times as the pages write them. Nothing here depends on the
 * language of the browser: the site is in English, wherever it is read.
 */

const UNITS = ['KB', 'MB', 'GB']

/**
 * The size of a file: `174 bytes`, `1.5 KB`. A megabyte is 1,024 kilobytes, as
 * in the limits of the page. The last digit is rounded up, so a file over a
 * limit never reads as the limit itself.
 */
export function fileSize(bytes: number): string {
  if (bytes < 1024) {
    return bytes === 1 ? '1 byte' : `${bytes} bytes`
  }
  let size = bytes / 1024
  let unit = 0
  while (size >= 1024 && unit < UNITS.length - 1) {
    size /= 1024
    unit++
  }
  return `${(Math.ceil(size * 10) / 10).toFixed(1)} ${UNITS[unit]}`
}

const MONTHS = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
]

/** The time of a record in UTC: `2 December 2026, 11:36:12 UTC`. */
export function utcTime(unixSeconds: number): string {
  return `${wallClock(unixSeconds)} UTC`
}

/**
 * The same time on the clock of the visitor: `2 December 2026, 12:36:12
 * UTC+1`.
 *
 * @param minutesAheadOfUtc how far that clock is from UTC at that time. By
 *   default, what the browser says for its own time zone.
 */
export function localTime(
  unixSeconds: number,
  minutesAheadOfUtc = -new Date(unixSeconds * 1000).getTimezoneOffset(),
): string {
  const sign = minutesAheadOfUtc < 0 ? '-' : '+'
  const hours = Math.floor(Math.abs(minutesAheadOfUtc) / 60)
  const minutes = Math.abs(minutesAheadOfUtc) % 60
  const offset = `${sign}${hours}${minutes === 0 ? '' : `:${two(minutes)}`}`
  return `${wallClock(unixSeconds + minutesAheadOfUtc * 60)} UTC${offset}`
}

/** The date and the time that a clock set to UTC shows at a Unix time. */
function wallClock(unixSeconds: number): string {
  const time = new Date(unixSeconds * 1000)
  const date = `${time.getUTCDate()} ${MONTHS[time.getUTCMonth()]} ${time.getUTCFullYear()}`
  return `${date}, ${two(time.getUTCHours())}:${two(time.getUTCMinutes())}:${two(time.getUTCSeconds())}`
}

function two(value: number): string {
  return String(value).padStart(2, '0')
}
