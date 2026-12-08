// @vitest-environment jsdom
import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import type { App } from '@/lib/api'
import { useLowStockFilter } from './low-stock-filter'

const apps: Array<App> = [
  { id: 1, name: 'Plenty', quantity: 20, isLowStock: false, updatedOn: '2026-12-04' },
  { id: 2, name: 'Scarce', quantity: 1, isLowStock: true, updatedOn: '2026-12-04' },
]

function List() {
  const { shown, toggle } = useLowStockFilter(apps)
  return (
    <>
      {toggle}
      <ul>
        {shown.map((w) => (
          <li key={w.id}>{w.name}</li>
        ))}
      </ul>
    </>
  )
}

async function renderWithTheSampleFlag(on: boolean) {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'apps.low-stock-filter': { variants: { on: true, off: false }, defaultVariant: on ? 'on' : 'off', disabled: false },
    }),
  )
  render(
    <OpenFeatureProvider>
      <List />
    </OpenFeatureProvider>,
  )
}

afterEach(async () => {
  cleanup()
  await OpenFeature.clearProviders()
})

describe('the sample flag apps.low-stock-filter', () => {
  it('off: no toggle, every app', async () => {
    await renderWithTheSampleFlag(false)

    expect(screen.queryByRole('button', { name: 'Low stock only' })).toBeNull()
    expect(screen.getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Plenty', 'Scarce'])
  })

  it('on: the toggle, unpressed, then pressed shows only low stock', async () => {
    await renderWithTheSampleFlag(true)

    const toggle = await screen.findByRole('button', { name: 'Low stock only' })
    expect(toggle.getAttribute('aria-pressed')).toBe('false')

    act(() => fireEvent.click(toggle))

    expect(toggle.getAttribute('aria-pressed')).toBe('true')
    expect(screen.getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Scarce'])
  })
})
