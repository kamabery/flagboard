// @vitest-environment jsdom
import { OpenFeature } from '@openfeature/web-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppHistory, AuditEntry } from '@/lib/api'
import { authStore } from '@/lib/auth'
import { renderRoute } from '@/components/registered-apps/render-route'
import { AppHistoryPage } from './app-history'
import { formatWhen } from './when-format'

// Local times, so the expected strings hold in any machine's time zone: the page shows the browser's local time.
const t1 = new Date(2026, 11, 14, 15, 42)
const t2 = new Date(2026, 11, 3, 9, 5)
const t3 = new Date(2026, 0, 1, 0, 0)

const entries: AuditEntry[] = [
  { flag: 'checkout', environment: 'prod', oldValue: false, newValue: true, who: 'ann@example.test', when: t1.toISOString() },
  { flag: 'search', environment: 'dev', oldValue: true, newValue: false, who: 'bob@example.test', when: t2.toISOString() },
  { flag: 'banner', environment: 'staging', oldValue: false, newValue: true, who: 'cy@example.test', when: t3.toISOString() },
]

const history: AppHistory = { app: 'shop', entries, more: false }
const none: AppHistory = { app: 'shop', entries: [], more: false }

const NOTE = 'Showing the newest 50 changes'

function renderPage(load: (name: string, signal?: AbortSignal) => Promise<AppHistory>) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={queryClient}>
      <AppHistoryPage name="shop" load={load} />
    </QueryClientProvider>,
  )
}

afterEach(async () => {
  cleanup()
  vi.unstubAllGlobals()
  authStore.setState(() => ({ enabled: false, user: null, error: null }))
  await OpenFeature.clearProviders()
})

describe('formatWhen', () => {
  it('AC9: a local date and time as "14 Dec 2026, 15:42"', () => {
    expect(formatWhen(t1.toISOString())).toBe('14 Dec 2026, 15:42')
    expect(formatWhen(t2.toISOString())).toBe('3 Dec 2026, 09:05')
    expect(formatWhen(t3.toISOString())).toBe('1 Jan 2026, 00:00')
  })
})

describe('the history page', () => {
  it('AC9: columns Flag, Environment, Old, New, Who, When; one row per entry in the API order', async () => {
    renderPage(() => Promise.resolve(history))

    const table = await screen.findByRole('table')
    expect(within(table).getAllByRole('columnheader').map((th) => th.textContent)).toEqual([
      'Flag',
      'Environment',
      'Old',
      'New',
      'Who',
      'When',
    ])

    const rows = within(table).getAllByRole('row').slice(1)
    expect(rows).toHaveLength(3)
    expect(rows.map((row) => within(row).getAllByRole('cell')[0].textContent)).toEqual(['checkout', 'search', 'banner'])

    const [flag, environment, oldValue, newValue, who, when] = within(rows[0]).getAllByRole('cell')
    expect(flag.textContent).toBe('checkout')
    expect(environment.textContent).toBe('prod')
    expect(oldValue.textContent).toBe('Off')
    expect(newValue.textContent).toBe('On')
    expect(who.textContent).toBe('ann@example.test')
    expect(when.textContent).toBe('14 Dec 2026, 15:42')
    expect(within(rows[1]).getAllByRole('cell')[5].textContent).toBe('3 Dec 2026, 09:05')
  })

  it("AC9: Old and New are the grid's badges, success for On and neutral for Off", async () => {
    renderPage(() => Promise.resolve(history))

    const table = await screen.findByRole('table')
    const [, , oldValue, newValue] = within(within(table).getAllByRole('row')[1]).getAllByRole('cell')
    const off = within(oldValue).getByText('Off')
    const on = within(newValue).getByText('On')
    expect(on.className).toContain('text-intent-success')
    expect(off.className).toContain('text-content-muted')
    expect(off.className).not.toContain('text-intent-success')
  })

  it('AC10: no entries says "No changes yet" and shows no table', async () => {
    renderPage(() => Promise.resolve(none))

    expect(await screen.findByText('No changes yet')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('AC11: more true shows the note under the heading', async () => {
    renderPage(() => Promise.resolve({ ...history, more: true }))

    const note = await screen.findByText(NOTE)
    const heading = screen.getByRole('heading', { level: 1 })
    expect(heading.compareDocumentPosition(note) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(note.compareDocumentPosition(screen.getByRole('table')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('AC11: more false shows no note', async () => {
    renderPage(() => Promise.resolve(history))

    await screen.findByRole('table')
    expect(screen.queryByText(NOTE)).toBeNull()
  })

  it('AC12: no button or switch in the table, and the loader is the only call made', async () => {
    const fetchSpy = vi.fn()
    vi.stubGlobal('fetch', fetchSpy)
    const load = vi.fn(() => Promise.resolve(history))

    renderPage(load)

    const table = await screen.findByRole('table')
    expect(within(table).queryByRole('button')).toBeNull()
    expect(within(table).queryByRole('switch')).toBeNull()
    expect(within(table).queryByRole('checkbox')).toBeNull()
    expect(screen.queryByRole('button')).toBeNull()
    expect(load).toHaveBeenCalledTimes(1)
    expect(load).toHaveBeenCalledWith('shop', expect.anything())
    expect(fetchSpy).not.toHaveBeenCalled()
  })

  it('a failed read shows a danger alert, not a table', async () => {
    renderPage(() => Promise.reject(new Error('GET /Apps/shop/history failed: 503')))

    expect((await screen.findByRole('alert')).textContent).toContain('Could not load the history for shop')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('sign-in on and nobody signed in asks to sign in, as the grid does, and asks the API nothing', async () => {
    authStore.setState(() => ({ enabled: true, user: null, error: null }))
    const load = vi.fn(() => Promise.resolve(history))

    renderPage(load)

    expect(screen.getByText(/sign in to see shop's history/i)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sign in' })).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
    expect(load).not.toHaveBeenCalled()
  })
})

describe('the /apps/<name>/history route', () => {
  const calls: Array<{ url: string; method: string }> = []

  beforeEach(() => {
    calls.length = 0
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        calls.push({ url: String(url), method: init?.method ?? 'GET' })
        const body = String(url).includes('/history') ? history : String(url).includes('/flags') ? { app: 'shop', environments: [], flags: [], canToggle: false } : []
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
  })

  // The route is code-split: its chunk can take a moment to load cold.
  const findCrumbs = () => screen.findByRole('navigation', { name: 'Breadcrumb' }, { timeout: 5000 })

  it('AC8: a Breadcrumb reads Apps / <name> / History; Apps and the name are links, History is current', async () => {
    await renderRoute('/apps/shop/history', false)

    const crumbs = await findCrumbs()
    const items = within(crumbs).getAllByRole('listitem')
    expect(items.map((item) => item.textContent)).toEqual(['Apps/', 'shop/', 'History'])

    expect(within(crumbs).getByRole('link', { name: 'Apps' }).getAttribute('href')).toBe('/apps')
    expect(within(crumbs).getByRole('link', { name: 'shop' }).getAttribute('href')).toBe('/apps/shop')
    expect(within(crumbs).getAllByRole('link')).toHaveLength(2)

    const current = within(crumbs).getByText('History')
    expect(current.getAttribute('aria-current')).toBe('page')
    expect(current.closest('a')).toBeNull()
  })

  it('AC8: the name crumb navigates in the client to the grid', async () => {
    const router = await renderRoute('/apps/shop/history', false, { 'flag-grid': true })

    const crumbs = await findCrumbs()
    expect(fireEvent.click(within(crumbs).getByRole('link', { name: 'shop' }))).toBe(false)

    await waitFor(() => expect(router.state.location.pathname).toBe('/apps/shop'))
  })

  it('AC9/AC12: through the route the page shows the API entries, and only ever GETs the history', async () => {
    await renderRoute('/apps/shop/history', false)

    const table = await screen.findByRole('table', undefined, { timeout: 5000 })
    expect(within(table).getAllByRole('row')).toHaveLength(4)
    expect(calls.length).toBeGreaterThan(0)
    for (const call of calls) {
      expect(call.method).toBe('GET')
      expect(call.url).toBe('/api/Apps/shop/history')
    }
  })
})
