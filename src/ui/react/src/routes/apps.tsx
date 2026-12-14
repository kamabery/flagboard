import { createFileRoute } from '@tanstack/react-router'
import { useLiveQuery } from '@tanstack/react-db'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { useLowStockFilter } from '@/components/apps/low-stock-filter'
import { parseAppsSearch } from '@/components/registered-apps/apps-search'
import { AppsByFlag } from '@/components/registered-apps/home-redirect'
import { RegisteredAppsList } from '@/components/registered-apps/registered-apps-list'
import { appsCollection } from '@/db/collections'
import { setDensity, useDensity, type Density } from '@/store/preferences'
import type { App } from '@/lib/api'

/**
 * `?q=<filter>&page=<n>` (J-054) belong to the registered list; both are optional, so a bare `/apps` is valid, and the
 * sample list (`apps-list` off) never reads them.
 */
export const Route = createFileRoute('/apps')({
  validateSearch: parseAppsSearch,
  component: Apps,
})

/** With `apps-list` on, the apps registered in the flag store (J-051); with it off, the sample App list below. */
function Apps() {
  return <AppsByFlag registered={<RegisteredAppsList />} sample={<AppsPage />} />
}

const densities: Array<{ value: Density; label: string }> = [
  { value: 'comfortable', label: 'Comfortable' },
  { value: 'compact', label: 'Compact' },
]

const dateFormat = new Intl.DateTimeFormat(undefined, {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
})

/**
 * The API sends a DateOnly ("2026-08-10"). `new Date()` would read that as UTC
 * midnight and render the previous day west of Greenwich, so parse it as local.
 */
function formatDate(isoDate: string): string {
  const [year, month, day] = isoDate.split('-').map(Number)
  return dateFormat.format(new Date(year, month - 1, day))
}

function AppsPage() {
  const density = useDensity()

  // Reads the DB collection, which syncs itself from the API through Query.
  const { data, isLoading, isError } = useLiveQuery((q) =>
    q.from({ app: appsCollection }).orderBy(({ app }) => app.name, 'asc'),
  )
  const { shown, toggle } = useLowStockFilter(data)

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-3xl font-semibold tracking-tight">Apps</h1>
          <p className="mt-1 text-sm text-content-muted">
            GET /api/Apps → flagboard.api
          </p>
        </div>

        <div className="flex items-center gap-2">
          {toggle}
          <div
            className="flex gap-1 rounded-control border border-border-subtle p-1"
            role="group"
            aria-label="Density"
          >
            {densities.map(({ value, label }) => (
              <Button
                key={value}
                variant={density === value ? 'primary' : 'ghost'}
                onClick={() => setDensity(value)}
                aria-pressed={density === value}
              >
                {label}
              </Button>
            ))}
          </div>
          <Button
            variant="secondary"
            onClick={() => appsCollection.utils.refetch()}
          >
            Refresh
          </Button>
        </div>
      </div>

      {isLoading && <p className="text-content-muted">Loading apps…</p>}

      {isError && (
        <Card>
          <CardTitle>Could not reach the API</CardTitle>
          <p className="mt-2 text-sm text-content-muted">
            Start it with <code>dotnet run</code> in{' '}
            <code>src/flagboard.api</code>, then hit Refresh. The dev server
            proxies <code>/api</code> to <code>http://localhost:5058</code>.
          </p>
        </Card>
      )}

      {!isLoading && !isError && (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {shown.map((app) => (
            <AppCard key={app.id} app={app} density={density} />
          ))}
        </div>
      )}
    </div>
  )
}

function AppCard({
  app,
  density,
}: {
  app: App
  density: Density
}) {
  return (
    <Card className={density === 'compact' ? 'space-y-0.5 py-3' : 'space-y-1'}>
      <CardTitle>{app.name}</CardTitle>
      <p className="text-3xl font-semibold tabular-nums">{app.quantity}</p>
      {density === 'comfortable' && (
        <p className="text-sm text-content-muted">
          Updated {formatDate(app.updatedOn)}
        </p>
      )}
      {app.isLowStock && (
        // Not colour alone: the badge carries its own text. The fill is the
        // subtle intent token with ordinary content text on it - the solid
        // intent-warning is a light amber and would fail contrast as text.
        <p>
          <span className="inline-block rounded-pill bg-intent-warning-subtle px-2 py-0.5 text-xs font-semibold text-content">
            Low stock
          </span>
        </p>
      )}
    </Card>
  )
}
