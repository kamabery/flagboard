import { Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, Tbody, Td, Th, Thead, Tr } from '@/components/ui/table'
import { registeredAppsQueryKey } from '@/db/collections'
import { fetchRegisteredApps, type RegisteredApp } from '@/lib/api'
import { signIn, useAuth } from '@/lib/auth'

/** What the list says with no app registered: where an app is registered, since it cannot be done here. */
export const noAppsMessage =
  'No apps registered yet. Register one in IaC/flagstore (terraform variable), then apply.'

/** The API's 503 (it cannot read the store) and any other failure read the same: the detail is in the API's log. */
export const unreadableMessage = 'Could not read the flag store'

const relative = new Intl.RelativeTimeFormat('en', { numeric: 'always' })

const exact = new Intl.DateTimeFormat('en', { dateStyle: 'medium', timeStyle: 'long' })

const units: Array<[Intl.RelativeTimeFormatUnit, number]> = [
  ['year', 365 * 24 * 60 * 60],
  ['month', 30 * 24 * 60 * 60],
  ['week', 7 * 24 * 60 * 60],
  ['day', 24 * 60 * 60],
  ['hour', 60 * 60],
  ['minute', 60],
]

/** "3 days ago", in the largest whole unit; under a minute is "just now". */
export function formatRelative(when: Date, now: Date): string {
  const seconds = (when.getTime() - now.getTime()) / 1000
  for (const [unit, size] of units) {
    if (Math.abs(seconds) >= size) return relative.format(Math.trunc(seconds / size), unit)
  }
  return 'just now'
}

/** The exact time, in the viewer's time zone, for the relative time's title. */
export function formatExact(when: Date): string {
  return exact.format(when)
}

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
          <Button onClick={() => void signIn()}>Sign in</Button>
        </Card>
      ) : apps.isError ? (
        <Alert intent="danger" title={unreadableMessage} />
      ) : apps.isSuccess && apps.data.length === 0 ? (
        <p data-testid="no-apps" className="text-sm text-content-muted">
          {noAppsMessage}
        </p>
      ) : (
        <section aria-label="Registered apps" aria-busy={apps.isPending}>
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
                ? apps.data.map((app) => <AppRow key={app.name} app={app} now={now()} />)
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
        </section>
      )}
    </div>
  )
}

function AppRow({ app, now }: { app: RegisteredApp; now: Date }) {
  const empty = app.flagCount === 0
  // An app with no flags has nothing to have changed, whatever its audit table holds.
  const lastChange = empty ? null : app.lastChange

  return (
    <Tr data-testid="registered-app">
      <Td>
        <Link
          to="/apps/$name"
          params={{ name: app.name }}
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
