import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { useQuery } from '@tanstack/react-query'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, Tbody, Td, Th, Thead, Tr } from '@/components/ui/table'
import { fetchAppFlags, type AppFlagGrid } from '@/lib/api'
import { signIn, useAuth } from '@/lib/auth'

type Load = (name: string, signal?: AbortSignal) => Promise<AppFlagGrid>

/**
 * The flag grid page for one app (docs/PRODUCT.md, feature 2), behind the `flag-grid` flag: off, there is no grid and
 * the API is not asked. With sign-in on, only a signed-in user sees it; anyone else is asked to sign in.
 */
export function FlagGridPage({ name, load = fetchAppFlags }: { name: string; load?: Load }) {
  const on = useBooleanFlagValue('flag-grid', false)
  const { enabled: signInOn, user } = useAuth()
  const mustSignIn = signInOn && !user

  const query = useQuery({
    queryKey: ['app-flags', name],
    queryFn: ({ signal }) => load(name, signal),
    enabled: on && !mustSignIn,
  })

  if (!on) {
    return <p className="p-10 text-center text-content-muted">Page not found.</p>
  }

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-semibold tracking-tight">{name}</h1>
        <p className="mt-1 text-sm text-content-muted">Flags by environment, read-only</p>
      </div>

      {mustSignIn ? (
        <Alert intent="info" title={`Sign in to see ${name}'s flags`}>
          <div className="mt-2">
            <Button variant="secondary" size="sm" onClick={() => void signIn()}>
              Sign in
            </Button>
          </div>
        </Alert>
      ) : (
        <section aria-label={`${name} flags`} aria-busy={query.isPending}>
          {query.isPending && (
            <div className="space-y-2">
              <Skeleton className="h-4 w-full" />
              <Skeleton className="h-4 w-4/5" />
              <Skeleton className="h-4 w-2/3" />
            </div>
          )}

          {query.isError && (
            <Alert intent="danger" title={`Could not load the flags for ${name}`}>
              {query.error.message}
            </Alert>
          )}

          {query.isSuccess && <FlagGrid grid={query.data} />}
        </section>
      )}
    </div>
  )
}

/**
 * One row per flag, one column per environment in the API's order. A cell reads On or Off in words, not colour alone,
 * and a flag with no row in an environment shows a distinct mark labelled "not registered", which is not Off.
 */
export function FlagGrid({ grid }: { grid: AppFlagGrid }) {
  if (grid.flags.length === 0) {
    return <p className="text-sm text-content-muted">No flags registered for {grid.app} yet</p>
  }

  return (
    <Table caption={`${grid.app} flags by environment`}>
      <Thead>
        <Tr>
          <Th>Flag</Th>
          {grid.environments.map((environment) => (
            <Th key={environment} className="whitespace-nowrap">
              {environment}
            </Th>
          ))}
        </Tr>
      </Thead>
      <Tbody>
        {grid.flags.map((flag) => (
          <Tr key={flag.key}>
            <Th scope="row" className="min-w-48 align-top font-normal text-content">
              <span className="block font-mono font-semibold">{flag.key}</span>
              {flag.description && (
                <span className="mt-0.5 block text-xs text-content-muted">{flag.description}</span>
              )}
            </Th>
            {grid.environments.map((environment) => (
              <Td key={environment} className="align-top whitespace-nowrap">
                <Cell enabled={flag.enabled[environment] ?? null} />
              </Td>
            ))}
          </Tr>
        ))}
      </Tbody>
    </Table>
  )
}

function Cell({ enabled }: { enabled: boolean | null }) {
  if (enabled === null) {
    return (
      <span role="img" aria-label="not registered" title="not registered" className="text-content-disabled">
        —
      </span>
    )
  }

  return enabled ? <Badge intent="success">On</Badge> : <Badge intent="neutral">Off</Badge>
}
