/** The apps list's place in the URL (J-054): `?q=<filter>&page=<n>`, both optional. */
export interface AppsSearch {
  /** The name filter. Absent when empty. */
  q?: string
  /** The page, from 1. Absent when it is 1. */
  page?: number
}

/** Apps per page on the list. */
export const PAGE_SIZE = 25

/**
 * The `validateSearch` of `/apps` and `/apps/<name>`. The URL is untrusted input: anything but a non-empty `q` and a
 * whole `page` above 1 is dropped, so `/apps?page=abc` or `?page=0` read as the plain list. A `page` past the last one
 * is kept here and shown as page 1 by `pageOf`, since only the list knows how many pages there are.
 */
export function parseAppsSearch(search: Record<string, unknown>): AppsSearch {
  const result: AppsSearch = {}

  // The router's parser reads `?q=123` as the number 123; it is still text to match.
  const q = typeof search.q === 'number' && Number.isFinite(search.q) ? String(search.q) : search.q
  if (typeof q === 'string' && q !== '') result.q = q

  const raw = search.page
  const page = typeof raw === 'number' ? raw : typeof raw === 'string' && /^\d+$/.test(raw) ? Number(raw) : NaN
  if (Number.isSafeInteger(page) && page > 1) result.page = page

  return result
}

/** The URL's search for a filter and a page: empty parts are left out, so the plain list stays `/apps`. */
export function appsSearch(q: string, page: number): AppsSearch {
  const result: AppsSearch = {}
  if (q !== '') result.q = q
  if (page > 1) result.page = page
  return result
}

/** The items whose name contains `q`, ignoring case. A plain `includes`: `q` is never a pattern. */
export function filterByName<T extends { name: string }>(items: ReadonlyArray<T>, q: string): Array<T> {
  const needle = q.toLowerCase()
  return items.filter((item) => item.name.toLowerCase().includes(needle))
}

/** One page of `items`. A page that does not exist (0, past the last) is page 1. */
export function pageOf<T>(items: ReadonlyArray<T>, page: number | undefined, size = PAGE_SIZE) {
  const pages = Math.max(1, Math.ceil(items.length / size))
  const current = page !== undefined && Number.isInteger(page) && page >= 1 && page <= pages ? page : 1
  return { rows: items.slice((current - 1) * size, current * size), page: current, pages }
}
