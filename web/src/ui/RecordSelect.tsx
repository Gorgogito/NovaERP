import { useEffect, useState } from 'react'
import { Select, type SelectProps } from '@mantine/core'
import { useDebouncedValue } from '@mantine/hooks'
import { useSession } from '../session'
import { errorText } from './format'
import type { Records } from './records'

const PAGE = 30

type Props<T extends { id: string }> = Omit<SelectProps, 'data' | 'value' | 'onChange' | 'searchable' | 'filter'> & {
  /** Lista de la API con sus filtros fijos, p. ej. /api/masterdata/items?active=true&use=sale */
  path: string
  records: Records<T>
  /** Texto con que se muestra cada registro. */
  format: (record: T) => string
  value: string | null
  onChange: (id: string | null, record: T | undefined) => void
}

/** Selector que busca en el servidor mientras se escribe, para que un catálogo grande no deje opciones fuera. */
export default function RecordSelect<T extends { id: string }>({ path, records, format, value, onChange, error, ...rest }: Props<T>) {
  const { api } = useSession()
  const [opened, setOpened] = useState(false)
  const [search, setSearch] = useState('')
  const [found, setFound] = useState<{ query: string; rows: T[]; err: string | null }>({ query: '', rows: [], err: null })
  const selected = records.get(value)
  // Con un registro elegido el cuadro muestra su nombre: eso no es una búsqueda.
  const typed = selected && search === format(selected) ? '' : search.trim()
  const [q] = useDebouncedValue(typed, 250)
  const query = `${path}${path.includes('?') ? '&' : '?'}take=${PAGE}${q ? `&q=${encodeURIComponent(q)}` : ''}`

  useEffect(() => {
    if (!opened) return
    let live = true
    api.request<T[]>(query).then(
      (rows) => { if (live) setFound({ query, rows, err: null }) },
      (x) => { if (live) setFound({ query, rows: [], err: errorText(x) }) })
    return () => { live = false }
  }, [api, query, opened])

  const rows = selected && !found.rows.some((r) => r.id === selected.id) ? [selected, ...found.rows] : found.rows
  const data = rows.map((r) => ({ value: r.id, label: format(r), disabled: false }))
  if (found.rows.length === PAGE) data.push({ value: 'more', label: 'Escriba para ver más resultados…', disabled: true })
  // El elegido sigue en los datos para que se vea su nombre, pero no aparece como resultado de una búsqueda que no lo incluye.
  const matches = new Set([...found.rows.map((r) => r.id), 'more'])

  return (
    <Select {...rest} searchable value={value} data={data} filter={({ options }) => (typed ? options.filter((o) => 'value' in o && matches.has(o.value)) : options)} error={error ?? found.err}
      nothingFoundMessage={found.query === query ? 'Sin coincidencias' : 'Buscando…'}
      onSearchChange={setSearch} onDropdownOpen={() => setOpened(true)} onDropdownClose={() => setOpened(false)}
      onChange={(id) => {
        const record = rows.find((r) => r.id === id)
        if (record) records.remember(record)
        onChange(id, record)
      }} />
  )
}
