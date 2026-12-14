import { createFileRoute } from '@tanstack/react-router'
import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { FlagGridPage } from '@/components/flag-grid/flag-grid'
import { parseAppsSearch } from '@/components/registered-apps/apps-search'
import { AppPlaceholder } from '@/components/registered-apps/app-placeholder'

/**
 * /apps/<name>: one app. `apps_` keeps it out of the /apps page's layout: it is its own page, not a child rendered over
 * the list. With `flag-grid` on it is the app's flag grid (J-052); otherwise it is the `apps-list` placeholder (J-051),
 * which is the not-found page while `apps-list` is off too.
 *
 * The list's `q` and `page` ride along (J-054), so the grid's "Apps" crumb returns to the filter and page you came from.
 */
export const Route = createFileRoute('/apps_/$name')({
  validateSearch: parseAppsSearch,
  component: AppPage,
})

function AppPage() {
  const { name } = Route.useParams()
  const list = Route.useSearch()
  const grid = useBooleanFlagValue('flag-grid', false)
  return grid ? <FlagGridPage name={name} list={list} /> : <AppPlaceholder name={name} />
}
