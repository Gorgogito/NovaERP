import { useCallback, useEffect, useState } from 'react'
import { useSession } from '../session'

/** Carga una lista desde la API y expone recarga y un helper para acciones con manejo de error. */
export function useLoad<T>(path: string) {
  const { api } = useSession()
  const [data, setData] = useState<T[]>([])
  const [err, setErr] = useState<string | null>(null)
  const load = useCallback(async () => {
    try { setData(await api.request<T[]>(path)); setErr(null) } catch (e) { setErr(e instanceof Error ? e.message : 'Error') }
  }, [api, path])
  // eslint-disable-next-line react-hooks/set-state-in-effect
  useEffect(() => { void load() }, [load])
  const act = useCallback(async (fn: () => Promise<unknown>) => {
    try { await fn(); setErr(null); await load(); return true } catch (e) { setErr(e instanceof Error ? e.message : 'Error'); return false }
  }, [load])
  return { data, err, load, act, api }
}

export const Err = ({ msg }: { msg: string | null }) => (msg ? <p role="alert" style={{ color: '#b00020' }}>{msg}</p> : null)
