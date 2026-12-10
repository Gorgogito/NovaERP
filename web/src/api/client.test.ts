import { describe, expect, it } from 'vitest'
import { ApiClient, ApiError, type KeyValueStore } from './client'

const memStore = (): KeyValueStore & { data: Map<string, string> } => {
  const data = new Map<string, string>()
  return { data, getItem: (k) => data.get(k) ?? null, setItem: (k, v) => void data.set(k, v), removeItem: (k) => void data.delete(k) }
}
const json = (status: number, body?: unknown) => new Response(body === undefined ? null : JSON.stringify(body), { status })
const tokens = (n: number) => ({ accessToken: `a${n}`, accessTokenExpiresAt: '2030-01-01T00:00:00Z', refreshToken: `r${n}` })

/** fetch simulado: cola de respuestas y registro de llamadas. */
function fakeFetch(handler: (url: string, init: RequestInit, n: number) => Response | Promise<Response>) {
  const calls: { url: string; init: RequestInit }[] = []
  const fn = (async (url: string, init: RequestInit) => { calls.push({ url, init }); return handler(url, init, calls.length) }) as unknown as typeof fetch
  return { fn, calls }
}

describe('ApiClient', () => {
  it('login guarda el refresh token y el cliente, y envía el Bearer después', async () => {
    const store = memStore()
    const { fn, calls } = fakeFetch((url) => (url === '/api/auth/login' ? json(200, tokens(1)) : json(200, { ok: true })))
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    expect(store.data.get('nova.refresh')).toBe('r1')
    expect(c.tenant).toBe('acme')
    await c.request('/api/users')
    expect((calls[1].init.headers as Record<string, string>).Authorization).toBe('Bearer a1')
  })

  it('un 401 renueva la sesión una vez y reintenta', async () => {
    const store = memStore()
    let usersCalls = 0
    const { fn } = fakeFetch((url) => {
      if (url === '/api/auth/login') return json(200, tokens(1))
      if (url === '/api/auth/refresh') return json(200, tokens(2))
      return ++usersCalls === 1 ? json(401) : json(200, [{ id: 1 }])
    })
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    expect(await c.request('/api/users')).toEqual([{ id: 1 }])
    expect(store.data.get('nova.refresh')).toBe('r2')
  })

  it('solicitudes simultáneas con 401 comparten UNA renovación', async () => {
    const store = memStore()
    let refreshes = 0
    const seen = new Set<string>()
    const { fn } = fakeFetch(async (url, init) => {
      if (url === '/api/auth/login') return json(200, tokens(1))
      if (url === '/api/auth/refresh') { refreshes++; await Promise.resolve(); return json(200, tokens(2)) }
      const key = `${url}|${(init.headers as Record<string, string>).Authorization}`
      const first = !seen.has(key); seen.add(key)
      return (init.headers as Record<string, string>).Authorization === 'Bearer a1' && first ? json(401) : json(200, { ok: 1 })
    })
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    await Promise.all([c.request('/api/a'), c.request('/api/b'), c.request('/api/c')])
    expect(refreshes).toBe(1)
  })

  it('si la renovación falla, cierra la sesión y avisa', async () => {
    const store = memStore()
    const { fn } = fakeFetch((url) => (url === '/api/auth/login' ? json(200, tokens(1)) : url === '/api/auth/refresh' ? json(401) : json(401)))
    const c = new ApiClient(store, fn)
    let ended = 0
    c.onSessionEnded = () => { ended++ }
    await c.login('acme', 'ana', 'x')
    await expect(c.request('/api/users')).rejects.toMatchObject({ status: 401 })
    expect(store.data.has('nova.refresh')).toBe(false)
    expect(ended).toBe(1)
  })

  it('no entra en bucle: tras un 401 persistente reintenta solo una vez', async () => {
    const store = memStore()
    let users = 0
    const { fn } = fakeFetch((url) => {
      if (url === '/api/auth/login') return json(200, tokens(1))
      if (url === '/api/auth/refresh') return json(200, tokens(2))
      users++; return json(401)
    })
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    await expect(c.request('/api/users')).rejects.toBeInstanceOf(ApiError)
    expect(users).toBe(2)
  })

  it('expone el detalle del problema de la API', async () => {
    const { fn } = fakeFetch((url) => (url === '/api/auth/login' ? json(401, { detail: 'Credenciales inválidas.' }) : json(200)))
    await expect(new ApiClient(memStore(), fn).login('a', 'b', 'c')).rejects.toMatchObject({ status: 401, detail: 'Credenciales inválidas.' })
  })

  it('restore usa el refresh token guardado; sin él devuelve false', async () => {
    const store = memStore()
    const { fn } = fakeFetch(() => json(200, tokens(5)))
    expect(await new ApiClient(store, fn).restore()).toBe(false)
    store.setItem('nova.refresh', 'viejo'); store.setItem('nova.tenant', 'acme')
    expect(await new ApiClient(store, fn).restore()).toBe(true)
    expect(store.data.get('nova.refresh')).toBe('r5')
  })

  it('logout limpia aunque la red falle', async () => {
    const store = memStore()
    let n = 0
    const { fn } = fakeFetch((url) => { if (url === '/api/auth/login') return json(200, tokens(1)); n++; throw new TypeError('sin red') })
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    await c.logout()
    expect(store.data.has('nova.refresh')).toBe(false)
    expect(n).toBe(1)
  })

  it('download devuelve el archivo, null si no existe y renueva la sesión ante un 401', async () => {
    const store = memStore()
    let n = 0
    const { fn, calls } = fakeFetch((url) => {
      if (url === '/api/auth/login') return json(200, tokens(1))
      if (url === '/api/auth/refresh') return json(200, tokens(2))
      if (url === '/api/file') return ++n === 1 ? json(401) : new Response('<xml/>', { status: 200 })
      if (url === '/api/none') return json(404)
      return json(204)
    })
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    expect(await (await c.download('/api/file'))!.text()).toBe('<xml/>')
    expect((calls.at(-1)!.init.headers as Record<string, string>).Authorization).toBe('Bearer a2')
    expect(await c.download('/api/none')).toBeNull()
    expect(await c.download('/api/empty')).toBeNull()
  })

  it('download propaga los errores del servidor', async () => {
    const store = memStore()
    const { fn } = fakeFetch((url) => (url === '/api/auth/login' ? json(200, tokens(1)) : json(500, { detail: 'falló' })))
    const c = new ApiClient(store, fn)
    await c.login('acme', 'ana', 'x')
    await expect(c.download('/api/x')).rejects.toBeInstanceOf(ApiError)
  })
})
