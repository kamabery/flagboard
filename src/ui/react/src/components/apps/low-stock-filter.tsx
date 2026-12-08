import { useState, type ReactNode } from 'react'
import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { Button } from '@/components/ui/button'
import type { App } from '@/lib/api'

/**
 * The scaffold's sample feature flag (flags.json, docs/FLAGS.md): a Low stock only toggle on the app list, there
 * only while `apps.low-stock-filter` is on. Off, the list is every app and there is no toggle, as if the feature
 * did not exist. Delete this with the flag once you have one of your own.
 */
export function useLowStockFilter(apps: Array<App>): { shown: Array<App>; toggle: ReactNode } {
  const on = useBooleanFlagValue('apps.low-stock-filter', false)
  const [pressed, setPressed] = useState(false)

  if (!on) {
    return { shown: apps, toggle: null }
  }

  return {
    shown: pressed ? apps.filter((app) => app.isLowStock) : apps,
    toggle: (
      <Button variant={pressed ? 'primary' : 'ghost'} aria-pressed={pressed} onClick={() => setPressed(!pressed)}>
        Low stock only
      </Button>
    ),
  }
}
