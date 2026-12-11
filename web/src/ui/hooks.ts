import { useCallback, useEffect, useRef, useState } from 'react'
import { useDebouncedValue } from '@mantine/hooks'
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

export interface Sort { key: string; desc: boolean }

/** Lo que `DataTable` necesita cuando la búsqueda, el orden y las páginas los resuelve la API. */
export interface ServerList {
  search: string
  onSearch: (text: string) => void
  sort: Sort | null
  onSort: (key: string) => void
  page: number
  onPage: (page: number) => void
  pageSize: number
  total: number
}

const PAGE_SIZE = 15
const EMPTY: never[] = []

/**
 * Una lista paginada de la API. `path` lleva los filtros fijos de la pantalla (al cambiar se vuelve a la primera página);
 * con null no consulta. Mientras llega la página nueva se conserva la anterior.
 */
export function useList<T>(path: string | null) {
  const { api } = useSession()
  const [search, setSearch] = useState('')
  const [sort, setSort] = useState<Sort | null>(null)
  const [at, setAt] = useState<{ path: string | null; page: number }>({ path, page: 1 })
  const [text] = useDebouncedValue(search.trim(), 250)
  const page = at.path === path ? at.page : 1

  let query: string | null = null
  if (path) {
    const params = new URLSearchParams({ take: String(PAGE_SIZE), page: String(page) })
    if (text) params.set('q', text)
    if (sort) { params.set('sort', sort.key); params.set('dir', sort.desc ? 'desc' : 'asc') }
    query = `${path}${path.includes('?') ? '&' : '?'}${params}`
  }

  const [state, setState] = useState<{ path: string | null; query: string | null; rows: T[]; total: number; err: string | null }>({ path: null, query: null, rows: [], total: 0, err: null })
  // Solo cuenta la respuesta de la última consulta pedida: una anterior puede llegar después.
  const latest = useRef(0)
  const reload = useCallback(async () => {
    if (!query) return
    const turn = ++latest.current
    try {
      const { rows, total } = await api.page<T>(query)
      if (turn !== latest.current) return
      // Una anulación puede dejar vacía la última página: se retrocede a la que ahora es la última.
      if (rows.length === 0 && total > 0 && page > 1) setAt({ path, page: Math.ceil(total / PAGE_SIZE) })
      else setState({ path, query, rows, total, err: null })
    } catch (x) { if (turn === latest.current) setState({ path, query, rows: [], total: 0, err: errorText(x) }) }
  }, [api, path, query, page])
  // eslint-disable-next-line react-hooks/set-state-in-effect
  useEffect(() => { void reload() }, [reload])

  const mine = path !== null && state.path === path
  const server: ServerList = {
    search, sort, page, pageSize: PAGE_SIZE, total: mine ? state.total : 0,
    onSearch: (value) => { setSearch(value); setAt({ path, page: 1 }) },
    // Ascendente, descendente y de vuelta al orden habitual.
    onSort: (key) => { setSort((s) => (s?.key !== key ? { key, desc: false } : s.desc ? null : { key, desc: true })); setAt({ path, page: 1 }) },
    onPage: (next) => setAt({ path, page: next }),
  }
  return { rows: mine ? state.rows : (EMPTY as T[]), err: mine ? state.err : null, loading: path !== null && state.query !== query, reload, server }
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
