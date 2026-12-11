import type { Me, TokenResponse } from './types'

/** Error de la API; `detail` viene del cuerpo problem+json cuando existe. */
export class ApiError extends Error {
  status: number
  detail: string
  constructor(status: number, detail: string) { super(detail); this.status = status; this.detail = detail }
}

export interface KeyValueStore {
  getItem(k: string): string | null
  setItem(k: string, v: string): void
  removeItem(k: string): void
}

const RT = 'nova.refresh', TENANT = 'nova.tenant'

/**
 * Cliente HTTP con sesión.
 * - El token de acceso vive solo en memoria (se pierde al recargar y se recupera con el refresh).
 * - El refresh token (de un solo uso) se guarda en `sessionStorage`: se borra al cerrar la pestaña.
 *   Compromiso aceptado por ahora: ante un XSS el refresh token sería legible; el backend lo rota
 *   y revoca toda la sesión si detecta reuso. Una cookie httpOnly sería más fuerte (pendiente).
 * - Si una solicitud recibe 401, se renueva la sesión UNA vez (varias solicitudes simultáneas comparten
 *   la misma renovación) y se reintenta; si falla, se cierra la sesión.
 */
export class ApiClient {
  private access: string | null = null
  private refreshing: Promise<boolean> | null = null
  onSessionEnded: () => void = () => {}

  private readonly store: KeyValueStore
  private readonly fetchFn: typeof fetch
  constructor(store: KeyValueStore, fetchFn: typeof fetch = (...a) => fetch(...a)) { this.store = store; this.fetchFn = fetchFn }

  get tenant(): string | null { return this.store.getItem(TENANT) }
  get hasSession(): boolean { return this.access !== null || this.store.getItem(RT) !== null }

  async login(tenant: string, username: string, password: string): Promise<void> {
    const res = await this.raw('/api/auth/login', { method: 'POST', body: { tenant, username, password } })
    if (!res.ok) throw await toError(res)
    this.setTokens(tenant, (await res.json()) as TokenResponse)
  }

  async logout(): Promise<void> {
    try { if (this.access) await this.raw('/api/auth/logout', { method: 'POST', auth: true }) } catch { /* sin red: igual se limpia */ }
    this.clear()
  }

  /** Recupera la sesión tras recargar la página (si hay refresh token). */
  async restore(): Promise<boolean> { return this.access ? true : this.refresh() }

  async me(): Promise<Me> { return this.request<Me>('/api/me') }

  async request<T>(path: string, init: { method?: string; body?: unknown } = {}): Promise<T> {
    const res = await this.send(path, init)
    return res.status === 204 ? (undefined as T) : ((await res.json()) as T)
  }

  /** Una página de una lista, con el total de coincidencias que informa la API en `X-Total-Count`. */
  async page<T>(path: string): Promise<{ rows: T[]; total: number }> {
    const res = await this.send(path)
    const rows = (await res.json()) as T[]
    return { rows, total: Number(res.headers.get('X-Total-Count') ?? rows.length) }
  }

  private async send(path: string, init: { method?: string; body?: unknown } = {}): Promise<Response> {
    let res = await this.raw(path, { ...init, auth: true })
    if (res.status === 401 && (await this.refresh())) res = await this.raw(path, { ...init, auth: true })
    if (res.status === 401) { this.clear(); throw new ApiError(401, 'La sesión expiró. Inicie sesión de nuevo.') }
    if (!res.ok) throw await toError(res)
    return res
  }

  /** Descarga un archivo (con autenticación) como Blob; null si no existe todavía (404/204). */
  async download(path: string): Promise<Blob | null> {
    let res = await this.raw(path, { auth: true })
    if (res.status === 401 && (await this.refresh())) res = await this.raw(path, { auth: true })
    if (res.status === 401) { this.clear(); throw new ApiError(401, 'La sesión expiró. Inicie sesión de nuevo.') }
    if (res.status === 404 || res.status === 204) return null
    if (!res.ok) throw await toError(res)
    return res.blob()
  }

  private refresh(): Promise<boolean> {
    this.refreshing ??= this.doRefresh().finally(() => { this.refreshing = null })
    return this.refreshing
  }

  private async doRefresh(): Promise<boolean> {
    const rt = this.store.getItem(RT), tenant = this.tenant
    if (!rt || !tenant) return false
    const res = await this.raw('/api/auth/refresh', { method: 'POST', body: { tenant, refreshToken: rt } }).catch(() => null)
    if (!res || !res.ok) { this.clear(); return false }
    this.setTokens(tenant, (await res.json()) as TokenResponse)
    return true
  }

  private raw(path: string, o: { method?: string; body?: unknown; auth?: boolean }): Promise<Response> {
    const headers: Record<string, string> = {}
    if (o.body !== undefined) headers['Content-Type'] = 'application/json'
    if (o.auth && this.access) headers.Authorization = `Bearer ${this.access}`
    return this.fetchFn(path, { method: o.method ?? 'GET', headers, body: o.body === undefined ? undefined : JSON.stringify(o.body) })
  }

  private setTokens(tenant: string, t: TokenResponse) {
    this.access = t.accessToken
    this.store.setItem(RT, t.refreshToken)
    this.store.setItem(TENANT, tenant)
  }

  private clear() {
    const had = this.hasSession
    this.access = null
    this.store.removeItem(RT)
    if (had) this.onSessionEnded()
  }
}

async function toError(res: Response): Promise<ApiError> {
  let detail = `Error ${res.status}`
  try { const j = await res.json(); if (typeof j?.detail === 'string') detail = j.detail } catch { /* sin cuerpo */ }
  return new ApiError(res.status, detail)
}
