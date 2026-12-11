import { Alert, Badge, Card, Stack } from '@mantine/core'
import type { RoleDto } from '../../api/types'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Roles() {
  const roles = useFetch<RoleDto[]>('/api/roles')
  const columns: Column<RoleDto>[] = [
    { key: 'name', header: 'Nombre', value: (r) => r.name },
    { key: 'code', header: 'Código', value: (r) => r.code },
    { key: 'system', header: 'Tipo', value: (r) => (r.isSystem ? 'Sistema' : 'Propio'), render: (r) => r.isSystem ? <Badge variant="light" color="gray">Sistema</Badge> : 'Propio' },
    { key: 'permissions', header: 'Permisos', value: (r) => r.permissions.length, numeric: true },
  ]
  return (
    <Stack>
      <PageHeader title="Roles" />
      {roles.err && <Alert color="red">{roles.err}</Alert>}
      <Card><DataTable data={roles.data ?? NONE} columns={columns} rowKey={(r) => r.id} loading={roles.loading} /></Card>
    </Stack>
  )
}
