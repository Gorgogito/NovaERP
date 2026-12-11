import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Modal, MultiSelect, PasswordInput, Stack, Switch, Text, TextInput } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type RoleDto, type UserDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Users() {
  const { can } = useSession()
  const manage = can(Permissions.UsersManage)
  const users = useFetch<UserDto[]>('/api/users')
  const roles = useFetch<RoleDto[]>(can(Permissions.RolesRead) ? '/api/roles' : null)
  const [editing, setEditing] = useState<UserDto | 'new' | null>(null)
  const [resetting, setResetting] = useState<UserDto | null>(null)
  const roleName = (code: string) => roles.data?.find((r) => r.code === code)?.name ?? code

  const columns: Column<UserDto>[] = [
    { key: 'username', header: 'Usuario', value: (u) => u.username },
    { key: 'name', header: 'Nombre', value: (u) => u.displayName },
    { key: 'email', header: 'Correo', value: (u) => u.email ?? '' },
    { key: 'roles', header: 'Roles', value: (u) => u.roles.map(roleName).join(', ') },
    { key: 'status', header: 'Estado', value: (u) => (u.isActive ? 'Activo' : 'Inactivo'), render: (u) => <Badge color={u.isActive ? 'teal' : 'gray'} variant="light">{u.isActive ? 'Activo' : 'Inactivo'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (u) => manage && <Group gap={4} wrap="nowrap">
      <Button size="compact-sm" variant="default" onClick={() => setEditing(u)}>Editar</Button>
      <Button size="compact-sm" variant="default" onClick={() => setResetting(u)}>Contraseña</Button>
    </Group> },
  ]
  return (
    <Stack>
      <PageHeader title="Usuarios">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing('new')}>Nuevo usuario</Button>}</PageHeader>
      {(users.err ?? roles.err) && <Alert color="red">{users.err ?? roles.err}</Alert>}
      <Card><DataTable data={users.data ?? NONE} columns={columns} rowKey={(u) => u.id} loading={users.loading} /></Card>
      {editing && <UserModal user={editing === 'new' ? null : editing} roles={roles.data ?? []} onClose={() => setEditing(null)} onSaved={users.reload} />}
      {resetting && <PasswordModal user={resetting} onClose={() => setResetting(null)} />}
    </Stack>
  )
}

function UserModal({ user, roles, onClose, onSaved }: { user: UserDto | null; roles: RoleDto[]; onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ username: '', displayName: user?.displayName ?? '', email: user?.email ?? '', password: '', isActive: user?.isActive ?? true })
  const [picked, setPicked] = useState<string[]>(user?.roles ?? [])
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const email = f.email.trim() || null
    if (user) await api.request(`/api/users/${user.id}`, { method: 'PUT', body: { displayName: f.displayName.trim(), email, isActive: f.isActive, roles: picked } })
    else await api.request('/api/users', { method: 'POST', body: { username: f.username.trim(), displayName: f.displayName.trim(), email, password: f.password, roles: picked } })
    onClose(); await onSaved()
  }, user ? 'Usuario actualizado.' : 'Usuario creado.') }
  return (
    <Modal opened onClose={onClose} title={user ? `Editar ${user.username}` : 'Nuevo usuario'}>
      <form onSubmit={submit}><Stack>
        {!user && <TextInput label="Usuario" description="De 3 a 50 caracteres; no se puede cambiar después" value={f.username} onChange={(e) => setF({ ...f, username: e.currentTarget.value })} minLength={3} maxLength={50} required data-autofocus />}
        <TextInput label="Nombre" value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.currentTarget.value })} maxLength={200} required data-autofocus={!!user} />
        <TextInput label="Correo" type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.currentTarget.value })} maxLength={200} />
        {!user && <PasswordInput label="Contraseña inicial" description="No puede contener el nombre de usuario" value={f.password} onChange={(e) => setF({ ...f, password: e.currentTarget.value })} required />}
        <MultiSelect label="Roles" placeholder={picked.length ? undefined : 'Elegir roles'} data={roles.map((r) => ({ value: r.code, label: r.name }))} value={picked} onChange={setPicked} />
        {user && <Switch label="Activo" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.currentTarget.checked })} />}
        {user && !f.isActive && <Text size="xs" c="dimmed">Al desactivarlo se cierran sus sesiones abiertas. Debe quedar al menos un administrador activo.</Text>}
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>{user ? 'Guardar' : 'Crear usuario'}</Button></Group>
      </Stack></form>
    </Modal>
  )
}

function PasswordModal({ user, onClose }: { user: UserDto; onClose: () => void }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [password, setPassword] = useState('')
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/users/${user.id}/password`, { method: 'POST', body: { newPassword: password } }); onClose()
  }, 'Contraseña cambiada; sus sesiones abiertas se cerraron.') }
  return (
    <Modal opened onClose={onClose} title={`Contraseña de ${user.username}`}>
      <form onSubmit={submit}><Stack>
        <PasswordInput label="Contraseña nueva" description="No puede contener el nombre de usuario" value={password} onChange={(e) => setPassword(e.currentTarget.value)} required data-autofocus />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Cambiar contraseña</Button></Group>
      </Stack></form>
    </Modal>
  )
}
