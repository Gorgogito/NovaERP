import { Alert, Badge, Button, Card, Stack } from '@mantine/core'
import { Permissions, type UserDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Users() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const users = useFetch<UserDto[]>('/api/users')
  const toggle = (u: UserDto) => void run(async () => {
    await api.request(`/api/users/${u.id}`, { method: 'PUT', body: { displayName: u.displayName, email: u.email, isActive: !u.isActive, roles: u.roles } }); await users.reload()
  }, u.isActive ? 'Usuario desactivado.' : 'Usuario activado.')
  const columns: Column<UserDto>[] = [
    { key: 'username', header: 'Usuario', value: (u) => u.username },
    { key: 'name', header: 'Nombre', value: (u) => u.displayName },
    { key: 'roles', header: 'Roles', value: (u) => u.roles.join(', ') },
    { key: 'status', header: 'Estado', value: (u) => (u.isActive ? 'Activo' : 'Inactivo'), render: (u) => <Badge color={u.isActive ? 'teal' : 'gray'} variant="light">{u.isActive ? 'Activo' : 'Inactivo'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (u) => can(Permissions.UsersManage) && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(u)}>{u.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]
  return (
    <Stack>
      <PageHeader title="Usuarios" />
      {users.err && <Alert color="red">{users.err}</Alert>}
      <Card><DataTable data={users.data ?? NONE} columns={columns} rowKey={(u) => u.id} loading={users.loading} /></Card>
    </Stack>
  )
}
