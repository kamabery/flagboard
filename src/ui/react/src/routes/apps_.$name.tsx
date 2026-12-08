import { createFileRoute } from '@tanstack/react-router'
import { AppPlaceholder } from '@/components/registered-apps/app-placeholder'

// `apps_`: beside /apps, not inside it, so the list needs no <Outlet />.
export const Route = createFileRoute('/apps_/$name')({
  component: AppDetail,
})

/** One registered app (J-051, behind `apps-list`): its name until the Flag grid feature fills it in. */
function AppDetail() {
  const { name } = Route.useParams()
  return <AppPlaceholder name={name} />
}
