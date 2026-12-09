import { InMemoryProvider, OpenFeature } from '@openfeature/web-sdk'
import { OpenFeatureProvider } from '@openfeature/react-sdk'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider, createMemoryHistory, createRouter } from '@tanstack/react-router'
import { render } from '@testing-library/react'
import { routeTree } from '@/routeTree.gen'

/**
 * Test support (J-051): the real route tree at `path`, with `apps-list` at `on` through an InMemoryProvider, as
 * low-stock-filter.test.tsx sets its flag. Returns the router, so a test can read where it ended up.
 */
export async function renderRoute(path: string, on: boolean) {
  await OpenFeature.setProviderAndWait(
    new InMemoryProvider({
      'apps-list': { variants: { on: true, off: false }, defaultVariant: on ? 'on' : 'off', disabled: false },
    }),
  )
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createRouter({
    routeTree,
    history: createMemoryHistory({ initialEntries: [path] }),
    context: { queryClient },
  })
  render(
    <OpenFeatureProvider>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </OpenFeatureProvider>,
  )
  return router
}
