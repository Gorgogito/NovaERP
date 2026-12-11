import { useState } from 'react'
import { Alert, Badge, Button, Card, Select, Stack, Text } from '@mantine/core'
import { useDebouncedValue } from '@mantine/hooks'
import { IconPlus } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { MdPerms, type ItemDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import { ITEM_KINDS, kindName, LIST_LIMIT, taxName } from './labels'

const NONE: never[] = []
const columns: Column<ItemDto>[] = [
  { key: 'code', header: 'Código', nowrap: true, value: (i) => i.code },
  { key: 'name', header: 'Nombre', value: (i) => i.name },
  { key: 'kind', header: 'Tipo', value: (i) => kindName(i.kind) },
  { key: 'uom', header: 'Unidad', value: (i) => i.uomCode },
  { key: 'tax', header: 'IGV', value: (i) => taxName(i.taxAffectation) },
  { key: 'price', header: 'Precio', numeric: true, value: (i) => i.listPrice, render: (i) => money(i.listPrice, i.currencyCode) },
  { key: 'status', header: 'Estado', value: (i) => (i.isActive ? 'Activo' : 'Inactivo'), render: (i) => !i.isActive && <Badge color="gray" variant="light">Inactivo</Badge> },
]

export default function Items() {
  const { can } = useSession()
  const navigate = useNavigate()
  const manage = can(MdPerms.ItemsManage)
  const [search, setSearch] = useState('')
  const [q] = useDebouncedValue(search.trim(), 300)
  const [kind, setKind] = useState<string | null>(null)
  const list = useFetch<ItemDto[]>(`/api/masterdata/items?take=${LIST_LIMIT}${q ? `&q=${encodeURIComponent(q)}` : ''}${kind ? `&kind=${kind}` : ''}`)

  return (
    <Stack>
      <PageHeader title="Artículos">
        {manage && <Button component={Link} to="/maestros/articulos/nuevo" leftSection={<IconPlus size={16} />}>Nuevo artículo</Button>}
      </PageHeader>
      {list.err && <Alert color="red">{list.err}</Alert>}
      <Card>
        <DataTable data={list.data ?? NONE} columns={columns} rowKey={(i) => i.id} onRowClick={manage ? (i) => navigate(`/maestros/articulos/${i.id}`) : undefined} loading={list.loading}
          onSearch={setSearch} empty={q ? 'Nada coincide con la búsqueda.' : 'Todavía no hay artículos.'}
          toolbar={<Select aria-label="Filtrar por tipo" placeholder="Todos los tipos" clearable value={kind} onChange={setKind} data={ITEM_KINDS} />} />
        {manage && <Text size="xs" c="dimmed" mt="sm">Pulse una fila para editar el artículo.</Text>}
        {list.data?.length === LIST_LIMIT && <Text size="xs" c="dimmed">Se muestran los primeros {LIST_LIMIT}. Busque por nombre o código para encontrar los demás.</Text>}
      </Card>
    </Stack>
  )
}
