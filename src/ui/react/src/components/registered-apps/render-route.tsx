import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider, createMemoryHistory, createRouter } from '@tanstack/react-router'
import { render } from '@testing-library/react'
import { routeTree } from '@/routeTree.gen'

const flag = (on: boolean) => ({ variants: { on: true, off: false }, defaultVariant: on ? 'on' : 'off', disabled: false })

/**
 * Test support (J-051): the real route tree at `path`, with `apps-list` at `on` through an InMemoryProvider, as
 * low-stock-filter.test.tsx sets its flag. `flags` sets any other flag a test needs (J-054: `flag-grid`); the rest are
 * off. Resolves once the route at `path` has loaded. Returns the router, so a test can read where it ended up.
 */
export async function renderRoute(path: string, on: boolean, flags: Record<string, boolean> = {}) {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'apps-list': flag(on),
      ...Object.fromEntries(Object.entries(flags).map(([key, value]) => [key, flag(value)])),
    }),
  )
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createRouter({
    routeTree,
    history: createMemoryHistory({ initialEntries: [path] }),
    context: { queryClient },
  })
  // The routes are code-split: load the first one's chunks before rendering, so a cold run (just after `npm ci`, with
  // several test files compiling the route tree at once) is not raced by a test's 1s `findBy`.
  await router.load()
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
  return router
}
