// @vitest-environment jsdom
import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AppFlagGrid } from '@/lib/api'
import { authStore } from '@/lib/auth'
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
}

const empty: AppFlagGrid = { app: 'shop', environments: [], flags: [] }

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
