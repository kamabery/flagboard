// @vitest-environment jsdom
import { OpenFeature } from '@openfeature/web-sdk'
import { cleanup, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { renderRoute } from './render-route'

// Every API read answers an empty list: the sample's /Apps and the registered apps alike.
beforeEach(() => {
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => new Response('[]', { status: 200, headers: { 'Content-Type': 'application/json' } })),
  )
})

afterEach(async () => {
  cleanup()
  vi.unstubAllGlobals()
  await OpenFeature.clearProviders()
})

describe('/ and /apps by apps-list', () => {
  it('off: / stays the dashboard', async () => {
    const router = await renderRoute('/', false)

    expect(await screen.findByRole('heading', { name: 'Home' })).toBeTruthy()
    expect(await screen.findByTestId('count-tile')).toBeTruthy()
    expect(router.state.location.pathname).toBe('/')
  })

  it('off: /apps is the sample App list as today', async () => {
    await renderRoute('/apps', false)

    expect(await screen.findByText('GET /api/Apps → flagboard.api')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeTruthy()
    expect(screen.queryByText('Registered in the flag store')).toBeNull()
  })

  it('on: / redirects to /apps, the registered apps', async () => {
    const router = await renderRoute('/', true)

    await waitFor(() => expect(router.state.location.pathname).toBe('/apps'))
    expect(await screen.findByText('Registered in the flag store')).toBeTruthy()
    expect(screen.queryByTestId('count-tile')).toBeNull()
  })

  it('on: /apps is the registered apps, not the sample', async () => {
    await renderRoute('/apps', true)

    expect(await screen.findByText('Registered in the flag store')).toBeTruthy()
    expect(screen.queryByText('GET /api/Apps → flagboard.api')).toBeNull()
  })
})
