import type { ReactNode } from 'react'
import { Navigate } from '@tanstack/react-router'
import { useAppsListFlag } from './apps-list-flag'

/**
 * `/` (J-051): with `apps-list` on, the apps list is home, so `/` redirects to `/apps`; with it off, `children` (the
 * scaffold's dashboard) as before. Nothing is shown until the flags have loaded, so the dashboard does not flash first.
 */
export function HomeRedirect({ children }: { children: ReactNode }) {
  const on = useAppsListFlag()
  if (on === undefined) return null
  return on ? <Navigate to="/apps" replace /> : children
}

/** `/apps` (J-051): the registered apps with `apps-list` on, else `sample` (the scaffold's App list) as before. */
export function AppsByFlag({ registered, sample }: { registered: ReactNode; sample: ReactNode }) {
  const on = useAppsListFlag()
  if (on === undefined) return null
  return on ? registered : sample
}
