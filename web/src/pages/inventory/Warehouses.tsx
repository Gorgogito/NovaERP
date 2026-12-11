import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Modal, Stack, Text, TextInput } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { InvPerms, type WarehouseDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Warehouses() {
  const { can, api } = useSession()
  const { run } = useAction()
  const warehouses = useFetch<WarehouseDto[]>('/api/inventory/warehouses')
  const [adding, setAdding] = useState(false)
  const manage = can(InvPerms.Manage)
  const toggle = (w: WarehouseDto) => void run(async () => {
    await api.request(`/api/inventory/warehouses/${w.id}`, { method: 'PUT', body: { code: w.code, name: w.name, isActive: !w.isActive } }); await warehouses.reload()
  }, w.isActive ? 'Almacén desactivado.' : 'Almacén activado.')

  const columns: Column<WarehouseDto>[] = [
    { key: 'code', header: 'Código', value: (w) => w.code },
    { key: 'name', header: 'Nombre', value: (w) => w.name },
    { key: 'establishment', header: 'Establecimiento', value: (w) => w.establishment },
    { key: 'status', header: 'Estado', value: (w) => (w.isActive ? 'Activo' : 'Inactivo'), render: (w) => <Badge color={w.isActive ? 'teal' : 'gray'} variant="light">{w.isActive ? 'Activo' : 'Inactivo'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (w) => manage && <Button size="compact-sm" variant="default" onClick={() => toggle(w)}>{w.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]

  return (
    <Stack>
      <PageHeader title="Almacenes">
        {manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nuevo almacén</Button>}
      </PageHeader>
      {warehouses.err && <Alert color="red">{warehouses.err}</Alert>}
      <Card>
        <DataTable data={warehouses.data ?? NONE} columns={columns} rowKey={(w) => w.id} loading={warehouses.loading} empty="No hay almacenes. Cree el primero con «Nuevo almacén»." />
        <Text size="xs" c="dimmed" mt="sm">Un almacén con stock no se puede desactivar: transfiera primero las existencias.</Text>
      </Card>
      {adding && <NewWarehouse onClose={() => setAdding(false)} onSaved={warehouses.reload} />}
    </Stack>
  )
}

function NewWarehouse({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ code: '', name: '', establishment: '0000' })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/inventory/warehouses', { method: 'POST', body: { ...f, code: f.code.toUpperCase(), isActive: true } })
    onClose(); await onSaved()
  }, 'Almacén creado.') }
  return (
    <Modal opened onClose={onClose} title="Nuevo almacén">
      <form onSubmit={submit}><Stack>
        <TextInput label="Código" maxLength={10} value={f.code} onChange={(e) => setF({ ...f, code: e.currentTarget.value.toUpperCase() })} required data-autofocus />
        <TextInput label="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.currentTarget.value })} required />
        <TextInput label="Establecimiento" description="Código del establecimiento anexo en el RUC (0000: domicilio fiscal)" value={f.establishment}
          onChange={(e) => setF({ ...f, establishment: e.currentTarget.value })} pattern="[0-9]{4}" maxLength={4} required />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear almacén</Button></Group>
      </Stack></form>
    </Modal>
  )
}
