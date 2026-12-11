import { useState } from 'react'
import { Alert, Anchor, Badge, Button, Card, Group, SegmentedControl, Stack, Text } from '@mantine/core'
import { useDebouncedValue } from '@mantine/hooks'
import { IconPlus } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { MdPerms, type PartnerSummary } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'
import { docTypeName, LIST_LIMIT } from './labels'

const NONE: never[] = []
const columns: Column<PartnerSummary>[] = [
  { key: 'code', header: 'Código', nowrap: true, value: (p) => p.code },
  { key: 'name', header: 'Razón social o nombre', value: (p) => p.legalName, render: (p) => <Anchor component={Link} to={`/maestros/socios/${p.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{p.legalName}</Anchor> },
  { key: 'doc', header: 'Documento', nowrap: true, value: (p) => p.docNumber ?? '', render: (p) => (p.docNumber ? `${docTypeName(p.docType)} ${p.docNumber}` : '—') },
  { key: 'role', header: 'Es', value: (p) => `${p.isCustomer ? 'C' : ''}${p.isSupplier ? 'P' : ''}`, render: (p) => <Group gap={4} wrap="nowrap">{p.isCustomer && <Badge variant="light">Cliente</Badge>}{p.isSupplier && <Badge variant="light" color="grape">Proveedor</Badge>}</Group> },
  { key: 'status', header: 'Estado', value: (p) => (p.isActive ? 'Activo' : 'Inactivo'), render: (p) => !p.isActive && <Badge color="gray" variant="light">Inactivo</Badge> },
]

export default function Partners() {
  const { can } = useSession()
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [q] = useDebouncedValue(search.trim(), 300)
  const [role, setRole] = useState('')
  const list = useFetch<PartnerSummary[]>(`/api/masterdata/partners?take=${LIST_LIMIT}${q ? `&q=${encodeURIComponent(q)}` : ''}${role ? `&role=${role}` : ''}`)

  return (
    <Stack>
      <PageHeader title="Clientes y proveedores">
        {can(MdPerms.PartnersManage) && <Button component={Link} to="/maestros/socios/nuevo" leftSection={<IconPlus size={16} />}>Nuevo</Button>}
      </PageHeader>
      {list.err && <Alert color="red">{list.err}</Alert>}
      <Card>
        <DataTable data={list.data ?? NONE} columns={columns} rowKey={(p) => p.id} onRowClick={(p) => navigate(`/maestros/socios/${p.id}`)} loading={list.loading}
          onSearch={setSearch} empty={q ? 'Nada coincide con la búsqueda.' : 'Todavía no hay clientes ni proveedores.'}
          toolbar={<SegmentedControl aria-label="Filtrar por tipo" value={role} onChange={setRole} data={[{ value: '', label: 'Todos' }, { value: 'customer', label: 'Clientes' }, { value: 'supplier', label: 'Proveedores' }]} />} />
        {list.data?.length === LIST_LIMIT && <Text size="xs" c="dimmed" mt="sm">Se muestran los primeros {LIST_LIMIT}. Busque por nombre, documento o código para encontrar los demás.</Text>}
      </Card>
    </Stack>
  )
}
