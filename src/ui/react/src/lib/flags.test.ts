import { ErrorCode, StandardResolutionReasons } from '@openfeature/web-sdk'
import { describe, expect, it, vi } from 'vitest'
import { ApiFlagProvider } from './flags'

const answering = (values: Record<string, boolean>) => vi.fn(async () => values)

describe('ApiFlagProvider', () => {
  it('answers what the server evaluated', async () => {
    const provider = new ApiFlagProvider(answering({ 'a.on': true, 'a.off': false }))
    await provider.initialize()

    expect(provider.resolveBooleanEvaluation('a.on', false)).toMatchObject({
      value: true,
      variant: 'on',
      reason: StandardResolutionReasons.STATIC,
    })
    expect(provider.resolveBooleanEvaluation('a.off', true)).toMatchObject({ value: false, variant: 'off' })
  })

  it('gives the default, flagged not found, for a key the server does not know', async () => {
    const provider = new ApiFlagProvider(answering({}))
    await provider.initialize()

    expect(provider.resolveBooleanEvaluation('a.missing', false)).toMatchObject({
      value: false,
      errorCode: ErrorCode.FLAG_NOT_FOUND,
    })
  })

  it('starts with every flag at its default when the API cannot be reached', async () => {
    const provider = new ApiFlagProvider(
      vi.fn(async () => {
        throw new TypeError('Failed to fetch')
      }),
    )

    await expect(provider.initialize()).resolves.toBeUndefined()
    expect(provider.resolveBooleanEvaluation('a.on', false).value).toBe(false)
  })
})
