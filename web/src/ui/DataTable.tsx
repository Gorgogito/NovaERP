import { useMemo, useState, type ReactNode } from 'react'
import { Group, Pagination, Skeleton, Stack, Table, Text, TextInput, UnstyledButton } from '@mantine/core'
import { IconArrowDown, IconArrowUp, IconSearch } from '@tabler/icons-react'
import {
  columnFilteringFeature, createFilteredRowModel, createPaginatedRowModel, createSortedRowModel, filterFn_includesString,
  globalFilteringFeature, rowPaginationFeature, rowSortingFeature, sortFn_alphanumeric, sortFn_basic, tableFeatures, useTable,
  type ColumnDef,
} from '@tanstack/react-table'
import type { ServerList } from './hooks'

export interface Column<T> {
  key: string
  header: string
  /** Valor por el que se ordena y se busca. */
  value: (row: T) => string | number
  render?: (row: T) => ReactNode
  numeric?: boolean
  /** Para números de documento y fechas, que no deben partirse en dos líneas. */
  nowrap?: boolean
  /** false en columnas que la API no sabe ordenar (acciones, datos de otro módulo). Solo cuenta con `server`. */
  sortable?: boolean
}

const features = tableFeatures({
  rowSortingFeature, columnFilteringFeature, globalFilteringFeature, rowPaginationFeature,
  sortedRowModel: createSortedRowModel(), filteredRowModel: createFilteredRowModel(), paginatedRowModel: createPaginatedRowModel(),
  filterFns: { includesString: filterFn_includesString },
  sortFns: { alphanumeric: sortFn_alphanumeric, basic: sortFn_basic },
})

interface Props<T> {
  data: T[]
  columns: Column<T>[]
  rowKey: (row: T) => string
  onRowClick?: (row: T) => void
  loading?: boolean
  empty?: string
  /** Filtros propios de la pantalla, junto al buscador. */
  toolbar?: ReactNode
  pageSize?: number
  /** Si se indica, la búsqueda la hace el servidor: la pantalla recibe el texto y entrega los datos ya filtrados. */
  onSearch?: (text: string) => void
  /** Búsqueda, orden y páginas resueltos por la API (`useList`): `data` es solo la página actual. */
  server?: ServerList
}

/** Tabla con búsqueda, orden por columna y paginación; sobre los datos cargados o, con `server`, sobre toda la lista. */
export default function DataTable<T extends object>({ data, columns, rowKey, onRowClick, loading, empty = 'No hay datos todavía.', toolbar, pageSize = 15, onSearch, server }: Props<T>) {
  const [search, setSearch] = useState('')
  const defs = useMemo(() => columns.map((c): ColumnDef<typeof features, T> => ({
    id: c.key, accessorFn: c.value, header: c.header,
    sortFn: c.numeric ? 'basic' : 'alphanumeric',
    cell: (ctx) => (c.render ? c.render(ctx.row.original) : String(ctx.getValue())),
  })), [columns])
  const table = useTable({
    features, data, columns: defs, getRowId: rowKey,
    globalFilterFn: 'includesString', getColumnCanGlobalFilter: () => true,
    initialState: { pagination: { pageIndex: 0, pageSize: server?.pageSize ?? pageSize } },
  })
  const numeric = new Set(columns.filter((c) => c.numeric).map((c) => c.key))
  const nowrap = new Set(columns.filter((c) => c.nowrap).map((c) => c.key))
  const fixed = new Set(columns.filter((c) => c.sortable === false).map((c) => c.key))
  const text = server ? server.search : search
  const total = server ? server.total : table.getFilteredRowModel().rows.length
  const pages = server ? Math.ceil(server.total / server.pageSize) : table.getPageCount()
  const page = server ? server.page : table.state.pagination.pageIndex + 1
  const type = (value: string) => {
    if (server) return server.onSearch(value)
    setSearch(value)
    if (onSearch) onSearch(value); else table.setGlobalFilter(value)
  }

  return (
    <Stack gap="sm">
      <Group justify="space-between">
        <TextInput placeholder="Buscar…" aria-label="Buscar en la tabla" leftSection={<IconSearch size={16} />} value={text}
          onChange={(e) => type(e.currentTarget.value)} w={{ base: '100%', xs: 280 }} />
        {toolbar}
      </Group>
      <Table.ScrollContainer minWidth={600}>
        <Table>
          <Table.Thead>
            {table.getHeaderGroups().map((g) => <Table.Tr key={g.id}>{g.headers.map((h) => {
              const sorted = server ? (server.sort?.key === h.column.id && (server.sort.desc ? 'desc' : 'asc')) : h.column.getIsSorted()
              const toggle = !server ? h.column.getToggleSortingHandler() : fixed.has(h.column.id) ? undefined : () => server.onSort(h.column.id)
              return <Table.Th key={h.id} className={numeric.has(h.column.id) ? 'num' : undefined} aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined}>
                <UnstyledButton onClick={toggle} fz="sm" fw={600}>
                  <table.FlexRender header={h} />{sorted === 'asc' && <IconArrowUp size={13} />}{sorted === 'desc' && <IconArrowDown size={13} />}
                </UnstyledButton>
              </Table.Th>
            })}</Table.Tr>)}
          </Table.Thead>
          <Table.Tbody>
            {loading && data.length === 0 && [0, 1, 2].map((i) => <Table.Tr key={i}><Table.Td colSpan={columns.length}><Skeleton height={14} /></Table.Td></Table.Tr>)}
            {table.getRowModel().rows.map((row) => <Table.Tr key={row.id} className={onRowClick ? 'row-link' : undefined} onClick={onRowClick ? () => onRowClick(row.original) : undefined}>
              {row.getAllCells().map((cell) => <Table.Td key={cell.id} className={numeric.has(cell.column.id) ? 'num' : undefined} style={nowrap.has(cell.column.id) ? { whiteSpace: 'nowrap' } : undefined}><table.FlexRender cell={cell} /></Table.Td>)}
            </Table.Tr>)}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {!loading && total === 0 && <Text c="dimmed" ta="center" py="md">{text ? 'Nada coincide con la búsqueda.' : empty}</Text>}
      {pages > 1 && <Group justify="space-between">
        <Text size="sm" c="dimmed">{total} registros</Text>
        <Pagination total={pages} value={page} onChange={(p) => (server ? server.onPage(p) : table.setPageIndex(p - 1))} size="sm" />
      </Group>}
    </Stack>
  )
}
