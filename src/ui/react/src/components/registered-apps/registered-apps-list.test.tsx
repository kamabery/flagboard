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
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { RegisteredApp } from '@/lib/api'
import { authStore } from '@/lib/auth'
import { AppsByFlag } from './home-redirect'
import { parseAppsSearch } from './apps-search'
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

/** /apps with `apps-list` on, the list reading `load`, inside a router so its links resolve. Returns the router. */
async function renderList(load: () => Promise<Array<RegisteredApp>>, path = '/apps') {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'apps-list': { variants: { on: true, off: false }, defaultVariant: 'on', disabled: false },
    }),
  )
  const root = createRootRoute({ component: Outlet })
  // The search is validated as the real routes do (routes/apps.tsx, routes/apps_.$name.tsx).
  const apps = createRoute({
    getParentRoute: () => root,
    path: '/apps',
    validateSearch: parseAppsSearch,
    component: () => (
      <AppsByFlag registered={<RegisteredAppsList load={load} now={() => now} />} sample={<p>sample</p>} />
    ),
  })
  const app = createRoute({
    getParentRoute: () => root,
    path: '/apps/$name',
    validateSearch: parseAppsSearch,
    component: () => <p>one app</p>,
  })
  const router = createRouter({
    routeTree: root.addChildren([apps, app]),
    history: createMemoryHistory({ initialEntries: [path] }),
  })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
  return router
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

// J-054: the filter box, 25 apps a page, and both in the URL.

/** `count` apps named `<prefix>-01`, `<prefix>-02`, … in that (the API's) order. */
function appsNamed(prefix: string, count: number): Array<RegisteredApp> {
  return Array.from({ length: count }, (_, i) => ({
    name: `${prefix}-${String(i + 1).padStart(2, '0')}`,
    flagCount: 0,
    environments: [],
    lastChange: null,
  }))
}

async function shownNames() {
  const rows = await screen.findAllByTestId('registered-app')
  return rows.map((row) => within(row).getByRole('link').textContent)
}

const filterBox = () => screen.getByLabelText('Filter by name') as HTMLInputElement

function type(text: string) {
  fireEvent.change(filterBox(), { target: { value: text } })
}

describe('filtering and paging the apps list (J-054)', () => {
  it('AC2: a "Filter by name" box between the heading and the table narrows to names containing the text, any case', async () => {
    const flagboard: RegisteredApp = { ...beta, name: 'flagboard' }
    await renderList(async () => [alpha, flagboard, gamma])

    expect(await shownNames()).toEqual(['alpha', 'flagboard', 'gamma'])
    const box = filterBox()
    const heading = screen.getByRole('heading', { level: 1, name: 'Apps' })
    const table = screen.getByRole('table')
    expect(heading.compareDocumentPosition(box) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(box.compareDocumentPosition(table) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    type('board')
    await waitFor(async () => expect(await shownNames()).toEqual(['flagboard']))

    type('BOARD')
    await waitFor(async () => expect(await shownNames()).toEqual(['flagboard']))
  })

  it('AC3: 30 apps are two pages of 25 in the API order; Prev and Next disable at the ends; Next writes page=2', async () => {
    const thirty = appsNamed('app', 30)
    const router = await renderList(async () => thirty)

    expect(await shownNames()).toEqual(thirty.slice(0, 25).map((a) => a.name))
    expect(screen.getByText('Page 1 of 2')).toBeTruthy()
    const prev = screen.getByRole('button', { name: 'Prev' }) as HTMLButtonElement
    const next = screen.getByRole('button', { name: 'Next' }) as HTMLButtonElement
    expect(prev.disabled).toBe(true)
    expect(next.disabled).toBe(false)

    fireEvent.click(next)

    await waitFor(async () => expect(await shownNames()).toEqual(thirty.slice(25).map((a) => a.name)))
    expect(screen.getByText('Page 2 of 2')).toBeTruthy()
    expect(router.state.location.search).toEqual({ page: 2 })
    expect((screen.getByRole('button', { name: 'Next' }) as HTMLButtonElement).disabled).toBe(true)
    expect((screen.getByRole('button', { name: 'Prev' }) as HTMLButtonElement).disabled).toBe(false)
  })

  it('AC4: 25 apps, or 30 filtered down to a few, render no Prev, no Next and no page count', async () => {
    await renderList(async () => appsNamed('app', 25))

    expect((await shownNames()).length).toBe(25)
    expect(screen.queryByRole('button', { name: 'Prev' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Next' })).toBeNull()
    expect(screen.queryByText(/^Page \d+ of \d+$/)).toBeNull()

    cleanup()
    await renderList(async () => appsNamed('app', 30))
    expect((await shownNames()).length).toBe(25)
    expect(screen.getByText('Page 1 of 2')).toBeTruthy()

    type('app-1')
    await waitFor(async () => expect((await shownNames()).length).toBe(10))
    expect(screen.queryByRole('button', { name: 'Prev' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Next' })).toBeNull()
    expect(screen.queryByText(/^Page \d+ of \d+$/)).toBeNull()
  })

  it('AC5: changing the filter on page 2 goes back to page 1 of the matches', async () => {
    const router = await renderList(async () => appsNamed('app', 30), '/apps?page=2')

    expect(await shownNames()).toEqual(['app-26', 'app-27', 'app-28', 'app-29', 'app-30'])

    type('app-0')

    // page is gone from the URL: page 1.
    await waitFor(() => expect(router.state.location.search).toEqual({ q: 'app-0' }))
    expect(await shownNames()).toEqual(appsNamed('app', 9).map((a) => a.name))
  })

  it('AC6: /apps?q=flag&page=2 opens on page 2 of the filtered list with flag in the box', async () => {
    const apps = [alpha, ...appsNamed('flag', 30), gamma]
    await renderList(async () => apps, '/apps?q=flag&page=2')

    expect(await shownNames()).toEqual(['flag-26', 'flag-27', 'flag-28', 'flag-29', 'flag-30'])
    expect(filterBox().value).toBe('flag')
    expect(screen.getByText('Page 2 of 2')).toBeTruthy()
  })

  it('AC6: typing writes q to the URL, and an empty filter on page 1 leaves the URL as plain /apps', async () => {
    const router = await renderList(async () => [alpha, gamma])
    await shownNames()

    type('alp')
    await waitFor(() => expect(router.state.location.search).toEqual({ q: 'alp' }))
    expect(router.state.location.href).toBe('/apps?q=alp')

    type('')
    await waitFor(() => expect(router.state.location.search).toEqual({}))
    expect(router.state.location.href).toBe('/apps')
  })

  it('AC7: a page past the last, a page that is not a number and page 0 all show page 1', async () => {
    const thirty = appsNamed('app', 30)
    const first = thirty.slice(0, 25).map((a) => a.name)

    for (const path of ['/apps?page=99', '/apps?page=abc', '/apps?page=0']) {
      await renderList(async () => thirty, path)
      expect(await shownNames(), path).toEqual(first)
      expect(screen.getByText('Page 1 of 2'), path).toBeTruthy()
      cleanup()
    }
  })

  it('AC8: no match replaces the table and paging with the message and Clear filter, which shows every app again', async () => {
    const thirty = appsNamed('app', 30)
    const router = await renderList(async () => thirty, '/apps?page=2')
    await shownNames()

    type('zzz')

    expect(await screen.findByText('No apps match "zzz".')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Next' })).toBeNull()
    expect(screen.queryByText(/^Page \d+ of \d+$/)).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'Clear filter' }))

    await waitFor(() => expect(router.state.location.search).toEqual({}))
    expect(filterBox().value).toBe('')
    expect(await shownNames()).toEqual(thirty.slice(0, 25).map((a) => a.name))
    expect(screen.getByText('Page 1 of 2')).toBeTruthy()
  })

  it('AC8: the filter text is shown as text, never as markup', async () => {
    await renderList(async () => [alpha])
    await shownNames()

    type('<b>x</b>')

    expect(await screen.findByText('No apps match "<b>x</b>".')).toBeTruthy()
    expect(document.querySelector('b')).toBeNull()
  })

  it('AC10: an app link carries the list\'s q and page, and opening it keeps them in the URL', async () => {
    const apps = [alpha, ...appsNamed('flag', 30)]
    const router = await renderList(async () => apps, '/apps?q=flag&page=2')

    await shownNames()
    const link = screen.getByRole('link', { name: 'flag-26' })
    expect(link.getAttribute('href')).toBe('/apps/flag-26?q=flag&page=2')

    fireEvent.click(link)

    await waitFor(() => expect(router.state.location.pathname).toBe('/apps/flag-26'))
    expect(router.state.location.search).toEqual({ q: 'flag', page: 2 })
  })
})
