import { createFileRoute } from '@tanstack/react-router'
import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { FlagGridPage } from '@/components/flag-grid/flag-grid'
import { AppPlaceholder } from '@/components/registered-apps/app-placeholder'

/**
 * /apps/<name>: one app. `apps_` keeps it out of the /apps page's layout: it is its own page, not a child rendered over
 * the list. With `flag-grid` on it is the app's flag grid (J-052); otherwise it is the `apps-list` placeholder (J-051),
 * which is the not-found page while `apps-list` is off too.
 */
export const Route = createFileRoute('/apps_/$name')({
  component: AppPage,
})

function AppPage() {
  const { name } = Route.useParams()
  const grid = useBooleanFlagValue('flag-grid', false)
  return grid ? <FlagGridPage name={name} /> : <AppPlaceholder name={name} />
}
