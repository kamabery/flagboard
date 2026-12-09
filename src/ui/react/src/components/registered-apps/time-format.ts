const relative = new Intl.RelativeTimeFormat('en', { numeric: 'always' })

const exact = new Intl.DateTimeFormat('en', { dateStyle: 'medium', timeStyle: 'long' })

const units: Array<[Intl.RelativeTimeFormatUnit, number]> = [
  ['year', 365 * 24 * 60 * 60],
  ['month', 30 * 24 * 60 * 60],
  ['week', 7 * 24 * 60 * 60],
  ['day', 24 * 60 * 60],
  ['hour', 60 * 60],
  ['minute', 60],
]

/** "3 days ago", in the largest whole unit; under a minute is "just now". */
export function formatRelative(when: Date, now: Date): string {
  const seconds = (when.getTime() - now.getTime()) / 1000
  for (const [unit, size] of units) {
    if (Math.abs(seconds) >= size) return relative.format(Math.trunc(seconds / size), unit)
  }
  return 'just now'
}

/** The exact time, in the viewer's time zone, for the relative time's title. */
export function formatExact(when: Date): string {
  return exact.format(when)
}
