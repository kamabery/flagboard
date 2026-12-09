import { Link, notFound } from '@tanstack/react-router'
import { Card } from '@/components/ui/card'
import { useAppsListFlag } from './apps-list-flag'

/**
 * `/apps/<name>` (J-051): the app's name, the place the Flag grid feature fills in. Behind `apps-list`: with it off the
 * route does not exist, so it is the not-found page. Nothing is decided until the flags have loaded.
 */
export function AppPlaceholder({ name }: { name: string }) {
  const on = useAppsListFlag()
  if (on === undefined) return null
  if (!on) throw notFound()

  return (
    <div className="space-y-6">
      <div>
        <Link to="/apps" className="text-sm text-brand underline">
          Apps
        </Link>
        <h1 className="mt-1 text-3xl font-semibold tracking-tight">{name}</h1>
      </div>
      <Card>
        <p className="text-sm text-content-muted">This app&apos;s flags will be shown here.</p>
      </Card>
    </div>
  )
}
