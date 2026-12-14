import { useQuery } from '@tanstack/react-query'
import { Alert } from '@/components/ui/alert'
import { Breadcrumb, BreadcrumbItem, BreadcrumbLinkItem } from '@/components/ui/breadcrumb'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, Tbody, Td, Th, Thead, Tr } from '@/components/ui/table'
import { OnOffBadge } from '@/components/flag-grid/flag-grid'
import type { AppsSearch } from '@/components/registered-apps/apps-search'
import { fetchAppHistory, type AppHistory } from '@/lib/api'
import { signIn, useAuth } from '@/lib/auth'

import { formatWhen } from './when-format'

type Load = (name: string, signal?: AbortSignal) => Promise<AppHistory>

/**
 * History (docs/PRODUCT.md, feature 4, J-055): the newest 50 flag changes for one app, newest first, read-only. Not
 * behind a flag. With sign-in on, only a signed-in user sees it; anyone else is asked to sign in, as on the grid.
 */
export function AppHistoryPage({
  name,
  list,
  load = fetchAppHistory,
}: {
  name: string
  /**
   * The apps list's filter and page, carried from the grid. Given (the route always gives it), a breadcrumb
   * "Apps / <name> / History" leads back; a bare render has no router and none.
   */
  list?: AppsSearch
  load?: Load
}) {
  const { enabled: signInOn, user } = useAuth()
  const mustSignIn = signInOn && !user

  const query = useQuery({
    queryKey: ['app-history', name],
    queryFn: ({ signal }) => load(name, signal),
    enabled: !mustSignIn,
  })

  return (
    <div className="space-y-6">
      <div>
        {list && (
          <Breadcrumb className="mb-2">
            <BreadcrumbLinkItem to="/apps" search={list}>
              Apps
            </BreadcrumbLinkItem>
            <BreadcrumbLinkItem to="/apps/$name" params={{ name }} search={list}>
              {name}
            </BreadcrumbLinkItem>
            <BreadcrumbItem current>History</BreadcrumbItem>
          </Breadcrumb>
        )}
        <h1 className="text-3xl font-semibold tracking-tight">{name}</h1>
        <p className="mt-1 text-sm text-content-muted">Flag changes, newest first</p>
        {query.isSuccess && query.data.more && (
          <p className="mt-1 text-sm text-content-muted">Showing the newest 50 changes</p>
        )}
      </div>

      {mustSignIn ? (
        <Alert intent="info" title={`Sign in to see ${name}'s history`}>
          <div className="mt-2">
            <Button variant="secondary" size="sm" onClick={() => void signIn()}>
              Sign in
            </Button>
          </div>
        </Alert>
      ) : (
        <section aria-label={`${name} history`} aria-busy={query.isPending} className="space-y-4">
          {query.isPending && (
            <div className="space-y-2">
              <Skeleton className="h-4 w-full" />
              <Skeleton className="h-4 w-4/5" />
              <Skeleton className="h-4 w-2/3" />
            </div>
          )}

          {query.isError && (
            <Alert intent="danger" title={`Could not load the history for ${name}`}>
              {query.error.message}
            </Alert>
          )}

          {query.isSuccess && <HistoryTable history={query.data} />}
        </section>
      )}
    </div>
  )
}

/** One row per entry in the API's order; Old and New are the grid's On/Off badges. Nothing in it can be changed. */
function HistoryTable({ history }: { history: AppHistory }) {
  if (history.entries.length === 0) {
    return <p className="text-sm text-content-muted">No changes yet</p>
  }

  return (
    <Table caption={`${history.app} flag changes, newest first`}>
      <Thead>
        <Tr>
          <Th>Flag</Th>
          <Th>Environment</Th>
          <Th>Old</Th>
          <Th>New</Th>
          <Th>Who</Th>
          <Th>When</Th>
        </Tr>
      </Thead>
      <Tbody>
        {history.entries.map((entry, index) => (
          <Tr key={`${entry.when}-${index}`}>
            <Td className="font-mono font-semibold">{entry.flag}</Td>
            <Td>{entry.environment}</Td>
            <Td>
              <OnOffBadge enabled={entry.oldValue} />
            </Td>
            <Td>
              <OnOffBadge enabled={entry.newValue} />
            </Td>
            <Td>{entry.who}</Td>
            <Td className="whitespace-nowrap tabular-nums">
              <time dateTime={entry.when}>{formatWhen(entry.when)}</time>
            </Td>
          </Tr>
        ))}
      </Tbody>
    </Table>
  )
}
