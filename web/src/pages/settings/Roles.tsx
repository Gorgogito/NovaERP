import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Checkbox, Group, Modal, Stack, Text, TextInput, Title } from '@mantine/core'
import { modals } from '@mantine/modals'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type RoleDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { group, permissionLabel } from './permissionLabels'

const NONE: never[] = []

export default function Roles() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const manage = can(Permissions.RolesManage)
  const roles = useFetch<RoleDto[]>('/api/roles')
  const catalog = useFetch<string[]>('/api/permissions')
  const [editing, setEditing] = useState<RoleDto | 'new' | null>(null)

  const remove = (r: RoleDto) => modals.openConfirmModal({
    title: `Eliminar el rol ${r.name}`, children: <Text size="sm">Los usuarios que lo tengan lo pierden. Esta acción no se puede deshacer.</Text>,
    labels: { confirm: 'Eliminar rol', cancel: 'Cancelar' }, confirmProps: { color: 'red' },
    onConfirm: () => void run(async () => { await api.request(`/api/roles/${r.id}`, { method: 'DELETE' }); await roles.reload() }, 'Rol eliminado.'),
  })
  const columns: Column<RoleDto>[] = [
    { key: 'name', header: 'Nombre', value: (r) => r.name },
    { key: 'code', header: 'Código', value: (r) => r.code },
    { key: 'system', header: 'Tipo', value: (r) => (r.isSystem ? 'Sistema' : 'Propio'), render: (r) => r.isSystem ? <Badge variant="light" color="gray">Sistema</Badge> : 'Propio' },
    { key: 'permissions', header: 'Permisos', value: (r) => r.permissions.length, numeric: true },
    { key: 'actions', header: '', value: () => '', render: (r) => <Group gap={4} wrap="nowrap">
      <Button size="compact-sm" variant="default" onClick={() => setEditing(r)}>{manage && !r.isSystem ? 'Editar' : 'Ver permisos'}</Button>
      {manage && !r.isSystem && <Button size="compact-sm" variant="default" color="red" loading={busy} onClick={() => remove(r)}>Eliminar</Button>}
    </Group> },
  ]
  return (
    <Stack>
      <PageHeader title="Roles">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing('new')}>Nuevo rol</Button>}</PageHeader>
      {(roles.err ?? catalog.err) && <Alert color="red">{roles.err ?? catalog.err}</Alert>}
      <Card>
        <DataTable data={roles.data ?? NONE} columns={columns} rowKey={(r) => r.id} loading={roles.loading} />
        <Text size="xs" c="dimmed" mt="sm">Los roles del sistema no se pueden modificar ni eliminar.</Text>
      </Card>
      {editing && catalog.data && <RoleModal role={editing === 'new' ? null : editing} catalog={catalog.data} readOnly={!manage || (editing !== 'new' && editing.isSystem)} onClose={() => setEditing(null)} onSaved={roles.reload} />}
    </Stack>
  )
}

function RoleModal({ role, catalog, readOnly, onClose, onSaved }: { role: RoleDto | null; catalog: string[]; readOnly: boolean; onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ code: role?.code ?? '', name: role?.name ?? '' })
  const [picked, setPicked] = useState<Set<string>>(new Set(role?.permissions ?? []))
  const toggle = (codes: string[], on: boolean) => setPicked((s) => { const n = new Set(s); for (const c of codes) { if (on) n.add(c); else n.delete(c) } return n })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const body = { code: f.code.trim(), name: f.name.trim(), permissions: [...picked].sort() }
    if (role) await api.request(`/api/roles/${role.id}`, { method: 'PUT', body }); else await api.request('/api/roles', { method: 'POST', body })
    onClose(); await onSaved()
  }, role ? 'Rol actualizado.' : 'Rol creado.') }
  return (
    <Modal opened onClose={onClose} size="xl" title={role ? (readOnly ? `Permisos de ${role.name}` : `Editar ${role.name}`) : 'Nuevo rol'}>
      <form onSubmit={submit}><Stack>
        <Group grow align="flex-start">
          <TextInput label="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.currentTarget.value })} maxLength={100} required disabled={readOnly} data-autofocus />
          <TextInput label="Código" description="2 a 50 caracteres" value={f.code} onChange={(e) => setF({ ...f, code: e.currentTarget.value })} minLength={2} maxLength={50} required disabled={readOnly} />
        </Group>
        <Text size="sm" c="dimmed">{picked.size} de {catalog.length} permisos</Text>
        {group(catalog).map((g) => {
          const all = g.codes.every((c) => picked.has(c)), some = g.codes.some((c) => picked.has(c))
          return <Stack key={g.module} gap={4}>
            <Checkbox label={<Title order={6}>{g.label}</Title>} checked={all} indeterminate={some && !all} disabled={readOnly} onChange={(e) => toggle(g.codes, e.currentTarget.checked)} />
            <Stack gap={2} ml="xl">{g.codes.map((c) => <Checkbox key={c} size="sm" disabled={readOnly} checked={picked.has(c)} onChange={(e) => toggle([c], e.currentTarget.checked)}
              label={<>{permissionLabel(c)} <Text span size="xs" c="dimmed">{c}</Text></>} />)}</Stack>
          </Stack>
        })}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>{readOnly ? 'Cerrar' : 'Cancelar'}</Button>
          {!readOnly && <Button type="submit" loading={busy}>{role ? 'Guardar' : 'Crear rol'}</Button>}
        </Group>
      </Stack></form>
    </Modal>
  )
}
