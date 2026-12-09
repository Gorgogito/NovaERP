export type ApiStatus = 'ready' | 'degraded' | 'down'

/** Interpreta la respuesta de /health/ready. Cualquier fallo de red cuenta como 'down'. */
export async function fetchApiStatus(fetchFn: typeof fetch = fetch): Promise<ApiStatus> {
  try {
    const res = await fetchFn('/health/ready')
    if (res.ok) return 'ready'
    return res.status === 503 ? 'degraded' : 'down'
  } catch {
    return 'down'
  }
}
