import type { ReactNode } from 'react'
import { Link, createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { HomeRedirect } from '@/components/registered-apps/home-redirect'
import { Alert } from '@/components/ui/alert'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/cn'
import { fetchApps } from '@/lib/api'
import { appsQueryKey } from '@/db/collections'

export const Route = createFileRoute('/')({
  component: Home,
})

/** With `apps-list` on, `/` is the apps list (J-051); with it off, the dashboard below. */
function Home() {
  return (
    <HomeRedirect>
      <HomePage />
    </HomeRedirect>
  )
}

/**
 * The dashboard home (docs/DESIGN.md, 4.1): a complete view of the entities,
 * not a description of the application. One tile and one panel per entity; the
 * scaffold owns one, so it has one of each. A new entity adds its own here. The
 * Blazor home (Pages/Home.razor) is the same page.
 */
function HomePage() {
  // Plain TanStack Query - the simplest way to talk to the dotnet API. It shares
  // the apps collection's key, so the list route reuses this cache.
  const apps = useQuery({
    queryKey: appsQueryKey,
    queryFn: ({ signal }) => fetchApps(signal),
  })

  const rows = apps.data ?? []
  // At most five rows: a panel that wants more is a list route (DESIGN.md 4.1).
  const recent = [...rows]
    .sort((a, b) => b.updatedOn.localeCompare(a.updatedOn))
    .slice(0, 5)

  return (
    <div className="space-y-6">
      <h1 className="text-3xl font-semibold tracking-tight">Home</h1>

      <div className="flex flex-wrap gap-3">
        <Link
          to="/apps"
          data-testid="count-tile"
          aria-label={`${rows.length} apps`}
          className={cn(
            'block min-w-40 flex-1 rounded-surface border border-border-subtle bg-surface-raised p-4',
            'shadow-raised transition-colors duration-[var(--motion-fast)] hover:border-border-strong',
            'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring',
          )}
        >
          <span className="text-xs font-semibold tracking-wide text-content-muted uppercase">
            Apps
          </span>
          <span className="mt-1 block text-3xl font-semibold tabular-nums">
            {apps.isPending ? '…' : rows.length}
          </span>
          <span className="text-sm text-content-muted">in total</span>
        </Link>
      </div>

      <Panel title="Recently updated apps" busy={apps.isPending}>
        {apps.isPending && (
          <div className="space-y-2">
            <Skeleton className="h-4 w-full" />
            <Skeleton className="h-4 w-4/5" />
            <Skeleton className="h-4 w-2/3" />
          </div>
        )}

        {apps.isError && (
          <Alert intent="danger" title="Could not load apps">
            {apps.error.message}
          </Alert>
        )}

        {apps.isSuccess && rows.length === 0 && (
          <p data-testid="first-run" className="text-sm text-content-muted">
            No apps yet. They appear here and on{' '}
            <Link to="/apps" className="text-brand underline">
              the list
            </Link>{' '}
            as soon as the API has one.
          </p>
        )}

        {apps.isSuccess && rows.length > 0 && (
          <ul className="space-y-2 text-sm">
            {recent.map((app) => (
              <li
                key={app.id}
                data-testid="recent-row"
                className="flex items-center justify-between gap-3"
              >
                <Link to="/apps" className="text-brand underline">
                  {app.name}
                </Link>
                <span className="tabular-nums text-content-muted">
                  {app.quantity}
                </span>
              </li>
            ))}
          </ul>
        )}
      </Panel>
    </div>
  )
}

/** Its own labelled region with its own aria-busy, so one slow query blocks nothing else. */
function Panel({
  title,
  busy,
  children,
}: {
  title: string
  busy?: boolean
  children: ReactNode
}) {
  return (
    <section
      aria-label={title}
      aria-busy={busy}
      data-testid="recent-panel"
      className="w-full rounded-surface border border-border-subtle bg-surface-raised"
    >
      <header className="flex items-center justify-between gap-4 border-b border-border-subtle px-4 py-3">
        <h2 className="text-sm font-semibold">{title}</h2>
        <Link
          to="/apps"
          className="rounded-control text-sm text-brand underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring"
        >
          View all
        </Link>
      </header>
      <div className="p-4">{children}</div>
    </section>
  )
}
