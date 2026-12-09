import { createCollection } from '@tanstack/react-db'
import { queryCollectionOptions } from '@tanstack/query-db-collection'
import { fetchApps, type App } from '@/lib/api'
import { queryClient } from '@/lib/query-client'
import { logError } from '@/lib/telemetry'

export const appsQueryKey = ['apps'] as const

/** The apps registered in the flag store (J-051), read with plain TanStack Query: a list, never edited here. */
export const registeredAppsQueryKey = ['registered-apps'] as const

/**
 * TanStack DB collection backed by TanStack Query. Components read it with
 * `useLiveQuery`, which re-runs incrementally instead of re-filtering on
 * every render.
 */
export const appsCollection = createCollection(
  queryCollectionOptions<App>({
    id: 'apps',
    queryClient,
    queryKey: appsQueryKey,
    queryFn: async ({ signal }) => {
      try {
        return await fetchApps(signal)
      } catch (error) {
        // The list's load failure, logged under the entity type (a list has no id).
        if (!signal.aborted) {
          logError(`Loading the apps failed: ${String(error)}`, { entity: { type: 'App' } })
        }
        throw error
      }
    },
    // The primary key from the API. `id` is optional in the generated type
    // because the server assigns it, but every row that has been served has one.
    getKey: (app) => app.id!,
  }),
)
