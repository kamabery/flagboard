// @vitest-environment jsdom
import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { FlagChangedError, type AppFlagGrid, type FlagState, type FlagToggle } from '@/lib/api'
import { authStore } from '@/lib/auth'
import { renderRoute } from '@/components/registered-apps/render-route'
import { FlagGrid, FlagGridPage } from './flag-grid'

const grid: AppFlagGrid = {
  app: 'shop',
  environments: ['preview', 'dev', 'prod', 'qa'],
  flags: [
    {
      key: 'checkout',
      description: 'The new checkout',
      enabled: { preview: true, dev: false, prod: null, qa: true },
    },
    {
      key: 'search',
      description: null,
      enabled: { preview: true, dev: null, prod: null, qa: null },
    },
  ],
  canToggle: false,
}

const empty: AppFlagGrid = { app: 'shop', environments: [], flags: [], canToggle: false }

async function renderPage(flagOn: boolean, load: (name: string) => Promise<AppFlagGrid>) {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'flag-grid': { variants: { on: true, off: false }, defaultVariant: flagOn ? 'on' : 'off', disabled: false },
    }),
  )
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <FlagGridPage name="shop" load={load} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
}

afterEach(async () => {
  cleanup()
  authStore.setState(() => ({ enabled: false, user: null, error: null }))
  await OpenFeature.clearProviders()
})

describe('the flag grid page, behind flag-grid', () => {
  it('AC7 off: no grid, and the API is not asked', async () => {
    const load = vi.fn(() => Promise.resolve(grid))

    await renderPage(false, load)

    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByText('checkout')).toBeNull()
    expect(load).not.toHaveBeenCalled()
  })

  it('AC8 on: the grid from the API', async () => {
    const load = vi.fn(() => Promise.resolve(grid))

    await renderPage(true, load)

    expect(await screen.findByRole('table')).toBeTruthy()
    expect(load).toHaveBeenCalledWith('shop', expect.anything())
  })

  it('AC11: sign-in on and nobody signed in asks to sign in instead of showing the grid', async () => {
    authStore.setState(() => ({ enabled: true, user: null, error: null }))
    const load = vi.fn(() => Promise.resolve(grid))

    await renderPage(true, load)

    expect(screen.getByRole('button', { name: 'Sign in' })).toBeTruthy()
    expect(screen.getByText(/sign in to see/i)).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
    expect(load).not.toHaveBeenCalled()
  })

  it('a signed-in user sees the grid', async () => {
    authStore.setState(() => ({ enabled: true, user: 'qa', error: null }))

    await renderPage(true, () => Promise.resolve(grid))

    expect(await screen.findByRole('table')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Sign in' })).toBeNull()
  })
})

describe('the flag grid', () => {
  it('AC8: one column header per environment in the API order, one row per flag with its key and description', () => {
    render(<FlagGrid grid={grid} />)

    const headers = screen.getAllByRole('columnheader').map((th) => th.textContent)
    expect(headers).toEqual(['Flag', 'preview', 'dev', 'prod', 'qa'])

    const rows = screen.getAllByRole('row').slice(1)
    expect(rows).toHaveLength(2)
    const first = within(rows[0]).getByRole('rowheader')
    expect(first.textContent).toContain('checkout')
    expect(first.textContent).toContain('The new checkout')
    expect(within(rows[1]).getByRole('rowheader').textContent).toContain('search')
  })

  it('AC9: on and off read differently in text, and only a null cell is labelled not registered', () => {
    render(<FlagGrid grid={grid} />)

    const checkout = screen.getAllByRole('row')[1]
    const [preview, dev, prod, qa] = within(checkout).getAllByRole('cell')

    expect(preview.textContent).toBe('On')
    expect(dev.textContent).toBe('Off')
    expect(qa.textContent).toBe('On')
    expect(preview.textContent).not.toBe(dev.textContent)

    expect(within(prod).getByLabelText('not registered')).toBeTruthy()
    expect(prod.textContent).not.toBe('Off')
    for (const cell of [preview, dev, qa]) {
      expect(within(cell).queryByLabelText('not registered')).toBeNull()
    }
    // search: preview on, then three not registered.
    const search = screen.getAllByRole('row')[2]
    expect(within(search).getAllByLabelText('not registered')).toHaveLength(3)
  })

  it('AC10: no rows says no flags are registered for the app yet', () => {
    render(<FlagGrid grid={empty} />)

    expect(screen.getByText('No flags registered for shop yet')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })
})

// J-053: toggling a flag on the grid, behind flag-toggle.

const READ_ONLY = 'Read-only: toggling needs the FlagAdmin role'

const toggleGrid: AppFlagGrid = {
  app: 'shop',
  environments: ['dev', 'prod'],
  flags: [
    { key: 'checkout', description: null, enabled: { dev: false, prod: true } },
    { key: 'search', description: null, enabled: { dev: true, prod: null } },
  ],
  canToggle: true,
}

type Toggle = (app: string, environment: string, key: string, body: FlagToggle) => Promise<FlagState>

const ok: Toggle = (app, environment, key, body) => Promise.resolve({ app, environment, key, enabled: body.enabled })

async function renderToggle(
  toggleOn: boolean,
  options: { grid?: AppFlagGrid; load?: (name: string) => Promise<AppFlagGrid>; toggle?: Toggle } = {},
) {
  const off = { variants: { on: true, off: false }, defaultVariant: 'off', disabled: false }
  const on = { ...off, defaultVariant: 'on' }
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({ 'flag-grid': on, 'flag-toggle': toggleOn ? on : off }),
  )
  const load = options.load ?? vi.fn(() => Promise.resolve(options.grid ?? toggleGrid))
  const toggle = options.toggle ?? vi.fn(ok)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <FlagGridPage name="shop" load={load} toggle={toggle} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
  await screen.findByRole('table')
  return { load, toggle }
}

function cellOf(key: string, environment: string) {
  const row = screen.getAllByRole('row').find((r) => within(r).queryByRole('rowheader')?.textContent?.includes(key))!
  const index = ['dev', 'prod'].indexOf(environment)
  return within(row).getAllByRole('cell')[index]
}

function switchOf(key: string, environment: string) {
  return screen.getByRole('switch', { name: `${key} in ${environment}` }) as HTMLInputElement
}

describe('toggling a flag (J-053, behind flag-toggle)', () => {
  beforeAll(() => {
    // jsdom has no modal dialog; the browser's showModal and close are stood in for with the open attribute and the
    // close event the Dialog component listens to.
    const proto = HTMLDialogElement.prototype
    proto.showModal ??= function (this: HTMLDialogElement) {
      this.setAttribute('open', '')
    }
    proto.close = function (this: HTMLDialogElement) {
      if (!this.hasAttribute('open')) return
      this.removeAttribute('open')
      this.dispatchEvent(new Event('close'))
    }
  })

  it('AC9 off: badges as today, no switch, no FlagAdmin line, and the toggle is never called', async () => {
    const { toggle } = await renderToggle(false)

    expect(screen.queryByRole('switch')).toBeNull()
    expect(screen.queryByText(READ_ONLY)).toBeNull()
    expect(cellOf('checkout', 'dev').textContent).toBe('Off')
    expect(cellOf('checkout', 'prod').textContent).toBe('On')
    expect(toggle).not.toHaveBeenCalled()
  })

  it('AC10: every cell with a row has an enabled switch labelled with flag and environment, On/Off beside it; "—" has none', async () => {
    await renderToggle(true)

    expect(screen.getAllByRole('switch')).toHaveLength(3)
    const dev = switchOf('checkout', 'dev')
    expect(dev.disabled).toBe(false)
    expect(dev.checked).toBe(false)
    expect(cellOf('checkout', 'dev').textContent).toContain('Off')
    expect(switchOf('checkout', 'prod').checked).toBe(true)
    expect(cellOf('checkout', 'prod').textContent).toContain('On')
    expect(switchOf('search', 'dev').checked).toBe(true)

    const missing = cellOf('search', 'prod')
    expect(within(missing).getByLabelText('not registered').textContent).toContain('—')
    expect(within(missing).queryByRole('switch')).toBeNull()
  })

  it('AC11: a non-prod flip calls toggle once with the opposite and the shown value, no dialog, then shows the new value', async () => {
    const { toggle } = await renderToggle(true)

    fireEvent.click(switchOf('checkout', 'dev'))

    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(switchOf('checkout', 'dev').checked).toBe(true))
    expect(toggle).toHaveBeenCalledTimes(1)
    expect(toggle).toHaveBeenCalledWith('shop', 'dev', 'checkout', { enabled: true, expected: false })
    expect(cellOf('checkout', 'dev').textContent).toContain('On')
  })

  it('AC12: a prod flip asks "Turn <flag> off in prod?"; Cancel makes no call and leaves the switch on', async () => {
    const { toggle } = await renderToggle(true)

    fireEvent.click(switchOf('checkout', 'prod'))

    const dialog = await screen.findByRole('dialog', { name: 'Turn checkout off in prod?' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(toggle).not.toHaveBeenCalled()
    expect(switchOf('checkout', 'prod').checked).toBe(true)
  })

  it('AC12: Esc on the prod confirmation makes no call either', async () => {
    const { toggle } = await renderToggle(true)

    fireEvent.click(switchOf('checkout', 'prod'))
    const dialog = await screen.findByRole('dialog', { name: 'Turn checkout off in prod?' })
    ;(dialog as HTMLDialogElement).close()

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(toggle).not.toHaveBeenCalled()
    expect(switchOf('checkout', 'prod').checked).toBe(true)
  })

  it('AC12: a prod flip on asks "Turn <flag> on in prod?" and confirming makes the call', async () => {
    const offInProd: AppFlagGrid = {
      ...toggleGrid,
      flags: [{ key: 'checkout', description: null, enabled: { dev: false, prod: false } }],
    }
    const { toggle } = await renderToggle(true, { grid: offInProd })

    fireEvent.click(switchOf('checkout', 'prod'))

    const dialog = await screen.findByRole('dialog', { name: 'Turn checkout on in prod?' })
    expect(toggle).not.toHaveBeenCalled()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Turn on' }))

    await waitFor(() => expect(toggle).toHaveBeenCalledTimes(1))
    expect(toggle).toHaveBeenCalledWith('shop', 'prod', 'checkout', { enabled: true, expected: false })
    await waitFor(() => expect(switchOf('checkout', 'prod').checked).toBe(true))
  })

  it('AC12: confirming "Turn <flag> off in prod?" makes the call', async () => {
    const { toggle } = await renderToggle(true)

    fireEvent.click(switchOf('checkout', 'prod'))
    const dialog = await screen.findByRole('dialog', { name: 'Turn checkout off in prod?' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Turn off' }))

    await waitFor(() => expect(toggle).toHaveBeenCalledWith('shop', 'prod', 'checkout', { enabled: false, expected: true }))
  })

  it('AC13: canToggle false disables every switch and says why under the heading', async () => {
    const { toggle } = await renderToggle(true, { grid: { ...toggleGrid, canToggle: false } })

    const switches = screen.getAllByRole('switch') as HTMLInputElement[]
    expect(switches).toHaveLength(3)
    for (const s of switches) expect(s.disabled).toBe(true)
    const line = screen.getByText(READ_ONLY)
    expect(line.compareDocumentPosition(screen.getByRole('heading', { name: 'shop' })) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy()

    fireEvent.click(switchOf('checkout', 'dev'))
    expect(toggle).not.toHaveBeenCalled()
  })

  it('AC13: canToggle true has no read-only line', async () => {
    await renderToggle(true)

    expect(screen.queryByText(READ_ONLY)).toBeNull()
  })

  it('AC14: a rejected toggle shows a danger alert above the grid naming flag and environment; the switch keeps the old value', async () => {
    const toggle = vi.fn<Toggle>(() => Promise.reject(new Error('PUT failed: 503')))
    await renderToggle(true, { toggle })

    fireEvent.click(switchOf('checkout', 'dev'))

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('checkout')
    expect(alert.textContent).toContain('dev')
    expect(alert.compareDocumentPosition(screen.getByRole('table')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(switchOf('checkout', 'dev').checked).toBe(false)
    expect(cellOf('checkout', 'dev').textContent).toContain('Off')
  })

  it('AC15: a 409 says the flag changed since the grid loaded, reloads the grid and shows the current value', async () => {
    const changed: AppFlagGrid = {
      ...toggleGrid,
      flags: [
        { key: 'checkout', description: null, enabled: { dev: true, prod: true } },
        { key: 'search', description: null, enabled: { dev: true, prod: null } },
      ],
    }
    const load = vi.fn<(name: string) => Promise<AppFlagGrid>>()
      .mockResolvedValueOnce(toggleGrid)
      .mockResolvedValue(changed)
    const toggle = vi.fn<Toggle>(() =>
      Promise.reject(new FlagChangedError({ app: 'shop', environment: 'dev', key: 'checkout', enabled: true })),
    )
    await renderToggle(true, { load, toggle })

    fireEvent.click(switchOf('checkout', 'dev'))

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toMatch(/changed since the grid loaded/)
    expect(alert.textContent).toContain('checkout')
    expect(alert.textContent).toContain('dev')
    await waitFor(() => expect(load).toHaveBeenCalledTimes(2))
    await waitFor(() => expect(switchOf('checkout', 'dev').checked).toBe(true))
    expect(toggle).toHaveBeenCalledTimes(1)
  })
})

// J-055: the History link, through the real /apps/<name> route.

describe('the History link on the flag grid (J-055)', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) =>
        new Response(
          JSON.stringify(String(url).includes('/history') ? { app: 'shop', entries: [], more: false } : grid),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        ),
      ),
    )
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('AC7: a "History" link near the heading leads to /apps/<name>/history, in the client', async () => {
    const router = await renderRoute('/apps/shop', true, { 'flag-grid': true })

    const heading = await screen.findByRole('heading', { level: 1, name: 'shop' }, { timeout: 5000 })
    const link = screen.getByRole('link', { name: 'History' })
    expect(link.getAttribute('href')).toBe('/apps/shop/history')
    // Near the heading: in the same header block, before the grid.
    expect(heading.parentElement!.parentElement!.contains(link)).toBe(true)
    expect(link.compareDocumentPosition(await screen.findByRole('table')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    expect(fireEvent.click(link)).toBe(false)

    await waitFor(() => expect(router.state.location.pathname).toBe('/apps/shop/history'))
    expect(await screen.findByText('No changes yet', undefined, { timeout: 5000 })).toBeTruthy()
  })
})

// J-054: the breadcrumb back to the list, through the real /apps/<name> route.

describe('the breadcrumb on the flag grid (J-054)', () => {
  beforeEach(() => {
    // The grid's read answers `grid`; the list's (after the crumb is clicked) answers no apps.
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) =>
        new Response(JSON.stringify(String(url).includes('/flags') ? grid : []), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    )
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  // /apps/<name> is code-split: its chunk can take a moment to load cold.
  const findCrumbs = () => screen.findByRole('navigation', { name: 'Breadcrumb' }, { timeout: 5000 })

  it('AC10: a Breadcrumb above the heading reads Apps / <name>; Apps links to the list, the name is the current crumb', async () => {
    await renderRoute('/apps/shop', true, { 'flag-grid': true })

    const crumbs = await findCrumbs()
    const heading = screen.getByRole('heading', { level: 1, name: 'shop' })
    expect(crumbs.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    const items = within(crumbs).getAllByRole('listitem')
    expect(items.map((item) => item.textContent)).toEqual(['Apps/', 'shop'])

    const apps = within(crumbs).getByRole('link', { name: 'Apps' })
    expect(apps.getAttribute('href')).toBe('/apps')

    const current = within(crumbs).getByText('shop')
    expect(current.getAttribute('aria-current')).toBe('page')
    expect(current.closest('a')).toBeNull()
    expect(within(crumbs).getAllByRole('link')).toHaveLength(1)
  })

  it("AC10: arriving from /apps?q=flag&page=2, the Apps crumb returns to that filter and page", async () => {
    await renderRoute('/apps/shop?q=flag&page=2', true, { 'flag-grid': true })

    const crumbs = await findCrumbs()
    expect(within(crumbs).getByRole('link', { name: 'Apps' }).getAttribute('href')).toBe('/apps?q=flag&page=2')
  })

  it('AC12: the Apps crumb navigates in the client, landing on /apps with the same search', async () => {
    const router = await renderRoute('/apps/shop?q=flag&page=2', true, { 'flag-grid': true })

    const crumbs = await findCrumbs()
    const apps = within(crumbs).getByRole('link', { name: 'Apps' })

    // A router link cancels the browser's own navigation (fireEvent returns false); a plain <a href> would not.
    expect(fireEvent.click(apps)).toBe(false)

    await waitFor(() => expect(router.state.location.pathname).toBe('/apps'))
    expect(router.state.location.search).toEqual({ q: 'flag', page: 2 })
    // The /apps route is code-split: its chunk can take a moment to load cold.
    expect(await screen.findByText('Registered in the flag store', undefined, { timeout: 5000 })).toBeTruthy()
  })
})
