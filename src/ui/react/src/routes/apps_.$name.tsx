import { createFileRoute } from '@tanstack/react-router'
import { FlagGridPage } from '@/components/flag-grid/flag-grid'

/**
 * /apps/<name>: one app's flag grid (feature 2), reached by URL only for now. `apps_` keeps it out of the /apps page's
 * layout: the grid is its own page, not a child rendered over the scaffold's list.
 */
export const Route = createFileRoute('/apps_/$name')({
  component: AppFlagsPage,
})

function AppFlagsPage() {
  const { name } = Route.useParams()
  return <FlagGridPage name={name} />
}
