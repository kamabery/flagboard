/**
 * Typed client for the dotnet `flagboard.api` service.
 *
 * Requests go to `/api/*` and are proxied to the API by Vite in dev
 * (see vite.config.ts), so the browser stays same-origin.
 *
 * The types are not written here — they are generated from
 * `contracts/api.openapi.json`, which the API's own test suite produces. Run
 * `npm run api:types` after changing an endpoint. See docs/ADDING-A-RESOURCE.md.
 */
import type { components } from './api.generated'
import { authHeaders } from './auth'

/** Generated from the API's OpenAPI document — do not hand-edit the shape. */
export type App = components['schemas']['App']

/** An app registered in the flag store (J-051, behind `apps-list`). Generated, like App. */
export type RegisteredApp = components['schemas']['RegisteredApp']

/** One app's flags across environments (GET /Apps/{name}/flags, behind the flag-grid flag). */
export type AppFlagGrid = components['schemas']['AppFlagGrid']

/** One flag's row of the grid: per environment its Enabled, or null where it has no row (not registered). */
export type AppFlag = components['schemas']['AppFlag']

/** One flag row's value, after a toggle or as it is now when a toggle was refused (PUT /Apps/{name}/flags/…). */
export type FlagState = components['schemas']['FlagState']

/** A toggle's body: the value to write and the value the grid showed. */
export type FlagToggle = components['schemas']['FlagToggle']

/** One app's newest 50 flag changes, newest first, and whether there are more (GET /Apps/{name}/history, J-055). */
export type AppHistory = components['schemas']['AppHistory']

/** One audit row: the flag, the environment, its old and new value, who changed it and when. */
export type AuditEntry = components['schemas']['AuditEntry']

const API_BASE = '/api'

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`${API_BASE}${path}`, {
    signal,
    headers: { Accept: 'application/json', ...(await authHeaders()) },
  })

  if (!response.ok) {
    throw new Error(
      `GET ${path} failed: ${response.status} ${response.statusText}`,
    )
  }

  return (await response.json()) as T
}

/** Every feature flag, evaluated by the server for this caller (see lib/flags.ts). */
export function fetchFlags(signal?: AbortSignal): Promise<Record<string, boolean>> {
  return getJson<Record<string, boolean>>('/Flags', signal)
}

export function fetchApps(signal?: AbortSignal): Promise<Array<App>> {
  return getJson<Array<App>>('/Apps', signal)
}

/**
 * Every app registered in the flag store, sorted by name (GET /registered-apps). Needs a signed-in caller when
 * sign-in is on; rejects on the 503 the API sends when it cannot read the store.
 */
export function fetchRegisteredApps(signal?: AbortSignal): Promise<Array<RegisteredApp>> {
  return getJson<Array<RegisteredApp>>('/registered-apps', signal)
}

export function fetchAppFlags(name: string, signal?: AbortSignal): Promise<AppFlagGrid> {
  return getJson<AppFlagGrid>(`/Apps/${encodeURIComponent(name)}/flags`, signal)
}

/** The newest 50 changes to one app's flags (read-only; needs a signed-in caller when sign-in is on). */
export function fetchAppHistory(name: string, signal?: AbortSignal): Promise<AppHistory> {
  return getJson<AppHistory>(`/Apps/${encodeURIComponent(name)}/history`, signal)
}

/** The toggle was refused because the row changed since the grid loaded (409); `current` is its value now. */
export class FlagChangedError extends Error {
  readonly current: FlagState | null

  constructor(current: FlagState | null) {
    super('The flag changed since the grid loaded')
    this.name = 'FlagChangedError'
    this.current = current
  }
}

/**
 * Turns one app's flag on or off in one environment (PUT /Apps/{name}/flags/{environment}/{key}, behind `flag-toggle`,
 * FlagAdmin only). Rejects with {@link FlagChangedError} on a 409 and with an Error on any other failure.
 */
export async function toggleAppFlag(
  app: string,
  environment: string,
  key: string,
  body: FlagToggle,
): Promise<FlagState> {
  const path = `/Apps/${encodeURIComponent(app)}/flags/${encodeURIComponent(environment)}/${encodeURIComponent(key)}`
  const response = await fetch(`${API_BASE}${path}`, {
    method: 'PUT',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json', ...(await authHeaders()) },
    body: JSON.stringify(body),
  })

  if (response.status === 409) {
    throw new FlagChangedError((await response.json().catch(() => null)) as FlagState | null)
  }

  if (!response.ok) {
    throw new Error(`PUT ${path} failed: ${response.status} ${response.statusText}`)
  }

  return (await response.json()) as FlagState
}
