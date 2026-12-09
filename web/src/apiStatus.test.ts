import { describe, expect, it } from 'vitest'
import { fetchApiStatus } from './apiStatus'

const respond = (status: number) => (async () => new Response(null, { status })) as unknown as typeof fetch

describe('fetchApiStatus', () => {
  it('200 -> ready', async () => expect(await fetchApiStatus(respond(200))).toBe('ready'))
  it('503 -> degraded', async () => expect(await fetchApiStatus(respond(503))).toBe('degraded'))
  it('500 -> down', async () => expect(await fetchApiStatus(respond(500))).toBe('down'))
  it('error de red -> down', async () => {
    const boom = (async () => { throw new TypeError('network') }) as unknown as typeof fetch
    expect(await fetchApiStatus(boom)).toBe('down')
  })
})
