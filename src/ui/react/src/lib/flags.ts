/**
 * Feature flags for the UI (docs/FLAGS.md), through OpenFeature.
 *
 * The server evaluates every flag (`GET /api/flags`) for this caller and environment, so the browser never reaches
 * the flag store. This provider reads that answer once, when OpenFeature starts it; a sign-in or sign-out reloads the
 * page, so it reads again then. Components ask with OpenFeature's useBooleanFlagValue, the key a string literal:
 * `factory check flags` finds flags by that spelling.
 */
import {
  ErrorCode,
  StandardResolutionReasons,
  type JsonValue,
  type Provider,
  type ResolutionDetails,
} from '@openfeature/web-sdk'
import { logError } from '@/lib/telemetry'

export type FlagValues = Record<string, boolean>

export class ApiFlagProvider implements Provider {
  readonly metadata = { name: 'api' } as const
  readonly runsOn = 'client' as const
  private readonly load: () => Promise<FlagValues>
  private values: FlagValues = {}

  constructor(load: () => Promise<FlagValues>) {
    this.load = load
  }

  async initialize(): Promise<void> {
    try {
      this.values = await this.load()
    } catch (error) {
      // Every flag at its default (off): the features stay dark and the page still works.
      logError(`Reading the feature flags failed: ${String(error)}`)
    }
  }

  resolveBooleanEvaluation(flagKey: string, defaultValue: boolean): ResolutionDetails<boolean> {
    const value = this.values[flagKey]
    return typeof value === 'boolean'
      ? { value, variant: value ? 'on' : 'off', reason: StandardResolutionReasons.STATIC }
      : { value: defaultValue, reason: StandardResolutionReasons.ERROR, errorCode: ErrorCode.FLAG_NOT_FOUND }
  }

  // The scaffold's flags are booleans (flags.json); any other type reads as its default.
  resolveStringEvaluation(_flagKey: string, defaultValue: string): ResolutionDetails<string> {
    return notBoolean(defaultValue)
  }

  resolveNumberEvaluation(_flagKey: string, defaultValue: number): ResolutionDetails<number> {
    return notBoolean(defaultValue)
  }

  resolveObjectEvaluation<T extends JsonValue>(_flagKey: string, defaultValue: T): ResolutionDetails<T> {
    return notBoolean(defaultValue)
  }
}

function notBoolean<T>(defaultValue: T): ResolutionDetails<T> {
  return { value: defaultValue, reason: StandardResolutionReasons.ERROR, errorCode: ErrorCode.TYPE_MISMATCH }
}
