// @vitest-environment jsdom
import { OpenFeature } from '@openfeature/web-sdk'
import { cleanup, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { renderRoute } from './render-route'

afterEach(async () => {
  cleanup()
  await OpenFeature.clearProviders()
})

describe('/apps/<name> by apps-list', () => {
  it("on: the app's name", async () => {
    await renderRoute('/apps/checkout-api', true)

    expect(await screen.findByRole('heading', { level: 1, name: 'checkout-api' })).toBeTruthy()
    expect(screen.queryByText(/Page not found/)).toBeNull()
  })

  it('J-054 AC11: the placeholder (flag-grid off) has no breadcrumb', async () => {
    await renderRoute('/apps/checkout-api?q=check&page=2', true, { 'flag-grid': false })

    expect(await screen.findByRole('heading', { level: 1, name: 'checkout-api' })).toBeTruthy()
    expect(screen.queryByRole('navigation', { name: 'Breadcrumb' })).toBeNull()
  })

  it('off: the not-found page', async () => {
    await renderRoute('/apps/checkout-api', false)

    expect(await screen.findByText(/Page not found/)).toBeTruthy()
    expect(screen.queryByRole('heading', { name: 'checkout-api' })).toBeNull()
  })
})
