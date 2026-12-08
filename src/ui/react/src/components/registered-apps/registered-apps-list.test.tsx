// @vitest-environment jsdom
import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import {
  Outlet,
  RouterProvider,
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
} from '@tanstack/react-router'
import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { RegisteredApp } from '@/lib/api'
import { authStore } from '@/lib/auth'
import { AppsByFlag } from './home-redirect'
import { RegisteredAppsList, noAppsMessage } from './registered-apps-list'
import { formatExact } from './time-format'

const now = new Date('2026-12-08T12:00:00Z')

const alpha: RegisteredApp = {
  name: 'alpha',
  flagCount: 5,
  environments: [
    { environment: 'dev', enabled: 3, total: 5 },
    { environment: 'prod', enabled: 2, total: 5 },
  ],
  lastChange: { who: 'kurt@example.test', when: '2026-12-05T12:00:00Z' },
}

const beta: RegisteredApp = { name: 'beta', flagCount: 0, environments: [], lastChange: null }

const gamma: RegisteredApp = {
  name: 'gamma',
  flagCount: 1,
  environments: [{ environment: 'prod', enabled: 0, total: 1 }],
  lastChange: null,
}

/** /apps with `apps-list` on, the list reading `load`, inside a router so its links resolve. */
async function renderList(load: () => Promise<Array<RegisteredApp>>) {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'apps-list': { variants: { on: true, off: false }, defaultVariant: 'on', disabled: false },
    }),
  )
  const root = createRootRoute({ component: Outlet })
  const apps = createRoute({
    getParentRoute: () => root,
    path: '/apps',
    component: () => (
      <AppsByFlag registered={<RegisteredAppsList load={load} now={() => now} />} sample={<p>sample</p>} />
    ),
  })
  const app = createRoute({ getParentRoute: () => root, path: '/apps/$name', component: () => <p>one app</p> })
  const router = createRouter({
    routeTree: root.addChildren([apps, app]),
    history: createMemoryHistory({ initialEntries: ['/apps'] }),
  })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
}

afterEach(async () => {
  cleanup()
  authStore.setState(() => ({ enabled: false, user: null, error: null }))
  await OpenFeature.clearProviders()
})

describe('the apps list behind apps-list', () => {
  it('one row per app in the order the API returns, each with its link, counts and last change', async () => {
    await renderList(async () => [alpha, gamma])

    const rows = await screen.findAllByTestId('registered-app')
    expect(rows.map((row) => within(row).getByRole('link').textContent)).toEqual(['alpha', 'gamma'])

    const first = rows[0]
    expect(within(first).getByRole('link', { name: 'alpha' }).getAttribute('href')).toBe('/apps/alpha')
    expect(within(first).getByTestId('flag-count').textContent).toBe('5 flags')
    expect(within(first).getAllByTestId('environment').map((env) => env.textContent)).toEqual([
      'dev 3/5 on',
      'prod 2/5 on',
    ])

    const time = within(first).getByTestId('last-change').querySelector('time')!
    expect(time.textContent).toBe('3 days ago by kurt@example.test')
    expect(time.getAttribute('dateTime')).toBe('2026-12-05T12:00:00Z')
    expect(time.getAttribute('title')).toBe(formatExact(new Date('2026-12-05T12:00:00Z')))
    expect(time.getAttribute('title')).toContain('2026')
  })

  it('an app with no flags reads 0 flags, no flags yet and never changed', async () => {
    await renderList(async () => [beta])

    const [row] = await screen.findAllByTestId('registered-app')
    expect(within(row).getByTestId('flag-count').textContent).toBe('0 flags')
    expect(within(row).getByText('no flags yet')).toBeTruthy()
    expect(within(row).queryAllByTestId('environment')).toEqual([])
    expect(within(row).getByTestId('last-change').textContent).toBe('never changed')
  })

  it('an app with flags but no last change reads never changed', async () => {
    await renderList(async () => [gamma])

    const [row] = await screen.findAllByTestId('registered-app')
    expect(within(row).getByTestId('flag-count').textContent).toBe('1 flag')
    expect(within(row).getAllByTestId('environment').map((env) => env.textContent)).toEqual(['prod 0/1 on'])
    expect(within(row).getByTestId('last-change').textContent).toBe('never changed')
  })

  it('no apps: exactly the empty message', async () => {
    await renderList(async () => [])

    const empty = await screen.findByTestId('no-apps')
    expect(empty.textContent).toBe(
      'No apps registered yet. Register one in IaC/flagstore (terraform variable), then apply.',
    )
    expect(empty.textContent).toBe(noAppsMessage)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('a failed request: the alert, and not the empty message', async () => {
    await renderList(async () => {
      throw new Error('GET /registered-apps failed: 503 Service Unavailable')
    })

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Could not read the flag store')
    expect(screen.queryByTestId('no-apps')).toBeNull()
    expect(screen.queryByText(noAppsMessage)).toBeNull()
    expect(screen.queryAllByTestId('registered-app')).toEqual([])
  })

  it('an anonymous visitor, with sign-in on, is asked to sign in and nothing is read', async () => {
    authStore.setState(() => ({ enabled: true, user: null, error: null }))
    const load = vi.fn(async () => [alpha])
    await renderList(load)

    expect(await screen.findByRole('button', { name: 'Sign in to view apps' })).toBeTruthy()
    // The header's own "Sign in" stays the only button with that exact name on the page (the deploy's telemetry step
    // clicks it with getByRole('button', { name: /^sign in$/i })).
    expect(screen.queryByRole('button', { name: /^sign in$/i })).toBeNull()
    expect(screen.getByText('Sign in to see the apps')).toBeTruthy()
    expect(screen.queryAllByTestId('registered-app')).toEqual([])
    expect(load).not.toHaveBeenCalled()
  })

  it('a signed-in visitor sees the list', async () => {
    authStore.setState(() => ({ enabled: true, user: 'Kurt', error: null }))
    await renderList(async () => [alpha])

    expect((await screen.findAllByTestId('registered-app')).length).toBe(1)
    expect(screen.queryByRole('button', { name: 'Sign in to view apps' })).toBeNull()
  })
})
