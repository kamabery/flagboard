import { useState } from 'react'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, Tbody, Td, Th, Thead, Tr } from '@/components/ui/table'
import { registeredAppsQueryKey } from '@/db/collections'
import { fetchRegisteredApps, type RegisteredApp } from '@/lib/api'
import { signIn, useAuth } from '@/lib/auth'
import { appsSearch, filterByName, pageOf, parseAppsSearch, type AppsSearch } from './apps-search'
import { formatExact, formatRelative } from './time-format'

/** What the list says with no app registered: where an app is registered, since it cannot be done here. */
export const noAppsMessage =
  'No apps registered yet. Register one in IaC/flagstore (terraform variable), then apply.'

/** The API's 503 (it cannot read the store) and any other failure read the same: the detail is in the API's log. */
export const unreadableMessage = 'Could not read the flag store'

function flagCount(count: number): string {
  return count === 1 ? '1 flag' : `${count} flags`
}

interface RegisteredAppsListProps {
  /** Reads the apps; the API by default. */
  load?: (signal: AbortSignal) => Promise<Array<RegisteredApp>>
  /** The clock the relative times are measured from. */
  now?: () => Date
}

/**
 * The apps registered in the central flag store (J-051, behind `apps-list`), one row each in the API's order (by
 * name): the name as a link to `/apps/<name>`, its flag count, "<env> X/Y on" per environment, and when and by whom it
 * was last toggled. Reading it needs a signed-in user when sign-in is on, so a signed-out visitor is asked to sign in
 * and nothing is fetched.
 */
export function RegisteredAppsList({ load = fetchRegisteredApps, now = () => new Date() }: RegisteredAppsListProps) {
  const auth = useAuth()
  const signedOut = auth.enabled && !auth.user

  const apps = useQuery({
    queryKey: registeredAppsQueryKey,
    queryFn: ({ signal }) => load(signal),
    enabled: !signedOut,
  })

  // J-054: the filter and page live in the URL (`?q=…&page=…`). The box keeps its own text so typing never waits on
  // the router; each change writes `q` and drops `page`, so a new filter starts on page 1.
  const search = parseAppsSearch(useSearch({ strict: false }))
  const navigate = useNavigate()
  const [text, setText] = useState(search.q ?? '')

  function filterBy(next: string) {
    setText(next)
    void navigate({ to: '/apps', search: appsSearch(next, 1), replace: true })
  }

  const matches = apps.isSuccess ? filterByName(apps.data, text) : []
  const shown = pageOf(matches, search.page)
  // What an app link carries, so the grid's "Apps" crumb comes back here: the page actually shown, not a bad one.
  const back = appsSearch(text, shown.page)

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-semibold tracking-tight">Apps</h1>
        <p className="mt-1 text-sm text-content-muted">Registered in the flag store</p>
      </div>

      {signedOut ? (
        <Card className="space-y-3">
          <CardTitle>Sign in to see the apps</CardTitle>
          <p className="text-sm text-content-muted">
            The apps registered in the flag store are shown to signed-in users only.
          </p>
          {/* Not plain "Sign in": the header's button keeps that name to itself, one match per page. */}
          <Button onClick={() => void signIn()}>Sign in to view apps</Button>
        </Card>
      ) : apps.isError ? (
        <Alert intent="danger" title={unreadableMessage} />
      ) : apps.isSuccess && apps.data.length === 0 ? (
        <p data-testid="no-apps" className="text-sm text-content-muted">
          {noAppsMessage}
        </p>
      ) : (
        <section aria-label="Registered apps" aria-busy={apps.isPending} className="space-y-4">
          <Field className="max-w-xs">
            <FieldLabel>Filter by name</FieldLabel>
            <Input type="search" value={text} onChange={(event) => filterBy(event.target.value)} />
          </Field>

          {apps.isSuccess && matches.length === 0 ? (
            <div className="space-y-3">
              {/* `text` is rendered as text by React, never as markup. */}
              <p data-testid="no-match" className="text-sm text-content-muted">
                No apps match "{text}".
              </p>
              <Button variant="secondary" size="sm" onClick={() => filterBy('')}>
                Clear filter
              </Button>
            </div>
          ) : (
            <>
              <Table caption="Registered apps">
                <Thead>
                  <Tr>
                    <Th>App</Th>
                    <Th>Flags</Th>
                    <Th>Environments</Th>
                    <Th>Last change</Th>
                  </Tr>
                </Thead>
                <Tbody>
                  {apps.isSuccess
                    ? shown.rows.map((app) => <AppRow key={app.name} app={app} now={now()} back={back} />)
                    : [0, 1, 2].map((row) => (
                        <Tr key={row}>
                          {[0, 1, 2, 3].map((cell) => (
                            <Td key={cell}>
                              <Skeleton className="h-4 w-full" />
                            </Td>
                          ))}
                        </Tr>
                      ))}
                </Tbody>
              </Table>

              {shown.pages > 1 && (
                <nav aria-label="Pages" className="flex items-center justify-center gap-3">
                  <Button
                    variant="secondary"
                    size="sm"
                    disabled={shown.page === 1}
                    onClick={() => void navigate({ to: '/apps', search: appsSearch(text, shown.page - 1) })}
                  >
                    Prev
                  </Button>
                  <span className="text-sm text-content-muted tabular-nums">
                    Page {shown.page} of {shown.pages}
                  </span>
                  <Button
                    variant="secondary"
                    size="sm"
                    disabled={shown.page === shown.pages}
                    onClick={() => void navigate({ to: '/apps', search: appsSearch(text, shown.page + 1) })}
                  >
                    Next
                  </Button>
                </nav>
              )}
            </>
          )}
        </section>
      )}
    </div>
  )
}

function AppRow({ app, now, back }: { app: RegisteredApp; now: Date; back: AppsSearch }) {
  const empty = app.flagCount === 0
  // An app with no flags has nothing to have changed, whatever its audit table holds.
  const lastChange = empty ? null : app.lastChange

  return (
    <Tr data-testid="registered-app">
      <Td>
        <Link
          to="/apps/$name"
          params={{ name: app.name }}
          search={back}
          className="rounded-control font-medium text-brand underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring"
        >
          {app.name}
        </Link>
      </Td>
      <Td data-testid="flag-count" className="tabular-nums">
        {flagCount(app.flagCount)}
      </Td>
      <Td>
        {empty || app.environments.length === 0 ? (
          <span className="text-content-muted">no flags yet</span>
        ) : (
          <ul className="flex flex-wrap gap-1">
            {app.environments.map((env) => (
              <li key={env.environment} data-testid="environment">
                <Badge>
                  {env.environment} {env.enabled}/{env.total} on
                </Badge>
              </li>
            ))}
          </ul>
        )}
      </Td>
      <Td data-testid="last-change">
        {lastChange ? (
          <time dateTime={lastChange.when} title={formatExact(new Date(lastChange.when))}>
            {formatRelative(new Date(lastChange.when), now)} by {lastChange.who}
          </time>
        ) : (
          <span className="text-content-muted">never changed</span>
        )}
      </Td>
    </Tr>
  )
}
