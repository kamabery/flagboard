import { useBooleanFlagValue, useOpenFeatureClientStatus } from '@openfeature/react-sdk'
import { ProviderStatus } from '@openfeature/web-sdk'

/**
 * `apps-list` (flags.json, J-051): the apps registered in the flag store at `/apps`, `/apps/<name>`, and `/`
 * redirecting to `/apps`. Off, the scaffold's sample App list and dashboard stay as they were.
 *
 * Undefined until the flags have loaded, so a deep link to `/apps/<name>` is not answered "not found" on the
 * default before the server's answer arrives. The one place the UI reads this key.
 */
export function useAppsListFlag(): boolean | undefined {
  const status = useOpenFeatureClientStatus()
  const on = useBooleanFlagValue('apps-list', false)
  return status === ProviderStatus.NOT_READY ? undefined : on
}
