import { createFileRoute } from '@tanstack/react-router'
import { AppHistoryPage } from '@/components/app-history/app-history'
import { parseAppsSearch } from '@/components/registered-apps/apps-search'

/**
 * /apps/<name>/history: one app's newest 50 flag changes (J-055). `apps_` and `$name_` keep it out of the list's and the
 * grid's layouts: it is its own page, not a child rendered over the grid. Not behind a flag (the human's choice).
 *
 * The list's `q` and `page` ride along from the grid, so the breadcrumb returns to the filter and page you came from.
 */
export const Route = createFileRoute('/apps_/$name_/history')({
  validateSearch: parseAppsSearch,
  component: AppHistoryRoute,
})

function AppHistoryRoute() {
  const { name } = Route.useParams()
  const list = Route.useSearch()
  return <AppHistoryPage name={name} list={list} />
}
