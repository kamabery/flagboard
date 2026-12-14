// @vitest-environment jsdom
import { OpenFeature } from '@openfeature/web-sdk'
import { cleanup, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { authStore } from '@/lib/auth'
import { renderRoute } from '@/components/registered-apps/render-route'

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
  authStore.setState(() => ({ enabled: false, user: null, error: null }))
  await OpenFeature.clearProviders()
})

/** The header: "Flag Management" as plain text, and no Home or Apps in the Main nav. */
async function expectHeader() {
  // The page header (the dashboard's panels have <header>s of their own).
  const title = await screen.findByText('Flag Management')
  const header = title.closest('header')!
  expect(within(header).getByRole('navigation', { name: 'Main' })).toBeTruthy()
  expect(title.closest('a')).toBeNull()
  expect(screen.queryByRole('link', { name: 'Flag Management' })).toBeNull()
  expect(within(header).queryByText('flagboard')).toBeNull()

  const main = screen.getByRole('navigation', { name: 'Main' })
  expect(within(main).queryByRole('link', { name: 'Home' })).toBeNull()
  expect(within(main).queryByRole('link', { name: 'Apps' })).toBeNull()
  // The dev-only style guide stays (tests run as a dev build), and so does the theme toggle.
  expect(within(main).getByRole('link', { name: 'Style guide' })).toBeTruthy()
  expect(within(header).getByRole('group', { name: 'Theme' })).toBeTruthy()
}

describe('the header (J-054)', () => {
  it('AC1: apps-list on, on /apps', async () => {
    await renderRoute('/apps', true)

    await expectHeader()
  })

  it('AC1: apps-list off, on /', async () => {
    await renderRoute('/', false)

    await expectHeader()
  })

  it('AC1: the sign-in control stays in the header', async () => {
    authStore.setState(() => ({ enabled: true, user: null, error: null }))
    await renderRoute('/', false)

    await expectHeader()
    const header = screen.getByText('Flag Management').closest('header')!
    expect(within(header).getByRole('button', { name: 'Sign in' })).toBeTruthy()
  })
})
