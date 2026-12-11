import { useCallback, useEffect, useState } from 'react'
import { notifications } from '@mantine/notifications'
import { useSession } from '../session'
import { errorText } from './format'

/** Lee un recurso de la API. Con path null no consulta (p. ej. sin permiso). */
export function useFetch<T>(path: string | null) {
  const { api } = useSession()
  const [state, setState] = useState<{ path: string | null; data: T | null; err: string | null }>({ path: null, data: null, err: null })
  const reload = useCallback(async () => {
    if (!path) return
    try { const data = await api.request<T>(path); setState({ path, data, err: null }) }
    catch (x) { setState({ path, data: null, err: errorText(x) }) }
  }, [api, path])
  // eslint-disable-next-line react-hooks/set-state-in-effect
  useEffect(() => { void reload() }, [reload])
  const current = state.path === path
  return { data: current ? state.data : null, err: current ? state.err : null, loading: path !== null && !current, reload }
}

/** Ejecuta una acción mostrando el resultado como aviso; devuelve false si falló. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const run = useCallback(async (fn: () => Promise<unknown>, success?: string) => {
    setBusy(true)
    try {
      await fn()
      if (success) notifications.show({ color: 'teal', message: success })
      return true
    } catch (x) {
      notifications.show({ color: 'red', title: 'No se pudo completar', message: errorText(x), autoClose: 10000 })
      return false
    } finally { setBusy(false) }
  }, [])
  return { busy, run }
}
