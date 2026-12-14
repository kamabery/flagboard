import { useState } from 'react'
import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { Link } from '@tanstack/react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Breadcrumb, BreadcrumbItem, BreadcrumbLinkItem } from '@/components/ui/breadcrumb'
import type { AppsSearch } from '@/components/registered-apps/apps-search'
import { Button } from '@/components/ui/button'
import { ConfirmDialog } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { Table, Tbody, Td, Th, Thead, Tr } from '@/components/ui/table'
import {
  FlagChangedError,
  fetchAppFlags,
  toggleAppFlag,
  type AppFlagGrid,
  type FlagState,
  type FlagToggle,
} from '@/lib/api'
import { signIn, useAuth } from '@/lib/auth'

type Load = (name: string, signal?: AbortSignal) => Promise<AppFlagGrid>
type Toggle = (app: string, environment: string, key: string, body: FlagToggle) => Promise<FlagState>

/** One cell's flip: the flag, the environment and the value it is turned to. */
interface Flip {
  key: string
  environment: string
  enabled: boolean
}

/** The environment whose flips are confirmed first. */
const PROD = 'prod'

const cellId = (key: string, environment: string) => `${key}\u0000${environment}`

/**
 * The flag grid page for one app (docs/PRODUCT.md, feature 2), behind the `flag-grid` flag: off, there is no grid and
 * the API is not asked. With sign-in on, only a signed-in user sees it; anyone else is asked to sign in.
 *
 * With `flag-toggle` on (J-053), each cell with a row is a switch: a FlagAdmin (the grid's `canToggle`) flips it, at once
 * outside prod and after a confirmation in prod. Off, the grid is read-only badges and the toggle is never called.
 */
export function FlagGridPage({
  name,
  list,
  load = fetchAppFlags,
  toggle = toggleAppFlag,
}: {
  name: string
  /**
   * The apps list's filter and page this grid was opened from (J-054). Given (the `/apps/<name>` route always gives
   * it), a breadcrumb "Apps / <name>" above the heading leads back to that list; a bare render has no router and none.
   */
  list?: AppsSearch
  load?: Load
  toggle?: Toggle
}) {
  const on = useBooleanFlagValue('flag-grid', false)
  const toggleOn = useBooleanFlagValue('flag-toggle', false)
  const { enabled: signInOn, user } = useAuth()
  const mustSignIn = signInOn && !user
  const queryClient = useQueryClient()
  const queryKey = ['app-flags', name]

  const query = useQuery({
    queryKey,
    queryFn: ({ signal }) => load(name, signal),
    enabled: on && !mustSignIn,
  })

  const [confirming, setConfirming] = useState<Flip | null>(null)
  const [busy, setBusy] = useState<ReadonlySet<string>>(new Set())
  const [failure, setFailure] = useState<{ title: string; detail: string } | null>(null)

  if (!on) {
    return <p className="p-10 text-center text-content-muted">Page not found.</p>
  }

  const switches = toggleOn && query.isSuccess
  const canToggle = switches && query.data.canToggle

  async function write(flip: Flip) {
    const id = cellId(flip.key, flip.environment)
    if (busy.has(id)) return
    setBusy((b) => new Set(b).add(id))
    setFailure(null)
    try {
      const state = await toggle(name, flip.environment, flip.key, { enabled: flip.enabled, expected: !flip.enabled })
      queryClient.setQueryData<AppFlagGrid>(queryKey, (grid) =>
        grid && {
          ...grid,
          flags: grid.flags.map((f) =>
            f.key === state.key ? { ...f, enabled: { ...f.enabled, [state.environment]: state.enabled } } : f,
          ),
        },
      )
    } catch (error) {
      if (error instanceof FlagChangedError) {
        setFailure({
          title: `${flip.key} in ${flip.environment} changed since the grid loaded`,
          detail: 'Nothing was written. The grid now shows its current value.',
        })
        void query.refetch()
      } else {
        setFailure({
          title: `Could not turn ${flip.key} ${flip.enabled ? 'on' : 'off'} in ${flip.environment}`,
          detail: error instanceof Error ? error.message : String(error),
        })
      }
    } finally {
      setBusy((b) => {
        const next = new Set(b)
        next.delete(id)
        return next
      })
    }
  }

  function flip(next: Flip) {
    if (!canToggle) return
    if (next.environment === PROD) setConfirming(next)
    else void write(next)
  }

  return (
    <div className="space-y-6">
      <div>
        {list && (
          <Breadcrumb className="mb-2">
            <BreadcrumbLinkItem to="/apps" search={list}>
              Apps
            </BreadcrumbLinkItem>
            <BreadcrumbItem current>{name}</BreadcrumbItem>
          </Breadcrumb>
        )}
        <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h1 className="text-3xl font-semibold tracking-tight">{name}</h1>
          {/* J-055: the app's change history. Only with the route's `list`: a bare render has no router to link with. */}
          {list && (
            <Link
              to="/apps/$name/history"
              params={{ name }}
              search={list}
              className="rounded-control text-sm font-medium text-brand underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring"
            >
              History
            </Link>
          )}
        </div>
        <p className="mt-1 text-sm text-content-muted">
          {canToggle ? 'Flags by environment' : 'Flags by environment, read-only'}
        </p>
        {switches && !canToggle && (
          <p className="mt-1 text-sm text-content-muted">Read-only: toggling needs the FlagAdmin role</p>
        )}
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
        <section aria-label={`${name} flags`} aria-busy={query.isPending} className="space-y-4">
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

          {failure && (
            <Alert intent="danger" title={failure.title} onDismiss={() => setFailure(null)}>
              {failure.detail}
            </Alert>
          )}

          {query.isSuccess && (
            <FlagGrid
              grid={query.data}
              toggling={switches ? { enabled: canToggle, busy, onFlip: flip } : undefined}
            />
          )}
        </section>
      )}

      {confirming && (
        <ConfirmDialog
          open
          title={`Turn ${confirming.key} ${confirming.enabled ? 'on' : 'off'} in ${PROD}?`}
          description={`This changes ${name} in production as soon as you confirm.`}
          confirmLabel={confirming.enabled ? 'Turn on' : 'Turn off'}
          destructive
          onClose={() => setConfirming(null)}
          onConfirm={() => {
            const next = confirming
            setConfirming(null)
            void write(next)
          }}
        />
      )}
    </div>
  )
}

interface Toggling {
  /** False for a caller without FlagAdmin: every switch is shown but disabled. */
  enabled: boolean
  /** Cells whose write is in flight; their switch is disabled until it lands, so it cannot be flipped twice. */
  busy: ReadonlySet<string>
  onFlip: (flip: Flip) => void
}

/**
 * One row per flag, one column per environment in the API's order. A cell reads On or Off in words, not colour alone,
 * and a flag with no row in an environment shows a distinct mark labelled "not registered", which is not Off. With
 * `toggling` (flag-toggle on), a cell with a row is a switch with On/Off beside it; a not-registered cell stays "—".
 */
export function FlagGrid({ grid, toggling }: { grid: AppFlagGrid; toggling?: Toggling }) {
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
                <Cell
                  flag={flag.key}
                  environment={environment}
                  enabled={flag.enabled[environment] ?? null}
                  toggling={toggling}
                />
              </Td>
            ))}
          </Tr>
        ))}
      </Tbody>
    </Table>
  )
}

function Cell({
  flag,
  environment,
  enabled,
  toggling,
}: {
  flag: string
  environment: string
  enabled: boolean | null
  toggling?: Toggling
}) {
  if (enabled === null) {
    return (
      <span role="img" aria-label="not registered" title="not registered" className="text-content-disabled">
        —
      </span>
    )
  }

  if (toggling) {
    return (
      <Switch
        label={enabled ? 'On' : 'Off'}
        aria-label={`${flag} in ${environment}`}
        checked={enabled}
        disabled={!toggling.enabled || toggling.busy.has(cellId(flag, environment))}
        onChange={() => toggling.onFlip({ key: flag, environment, enabled: !enabled })}
      />
    )
  }

  return <OnOffBadge enabled={enabled} />
}

/** A flag value as the grid reads it: On (success) or Off (neutral), in words. The history's Old and New use it too. */
export function OnOffBadge({ enabled }: { enabled: boolean }) {
  return enabled ? <Badge intent="success">On</Badge> : <Badge intent="neutral">Off</Badge>
}
