import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Checkbox, Group, Modal, Select, Stack, Text, TextInput } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type UdfDefinitionDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []
const TYPES = [{ value: 'text', label: 'Texto' }, { value: 'number', label: 'Número' }, { value: 'date', label: 'Fecha' }, { value: 'boolean', label: 'Casilla' }, { value: 'list', label: 'Lista' }]
const typeName = (t: string) => TYPES.find((x) => x.value === t)?.label ?? t

export default function Udf() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const defs = useFetch<UdfDefinitionDto[]>('/api/udf')
  const [adding, setAdding] = useState(false)
  const manage = can(Permissions.SettingsManage)
  const toggle = (d: UdfDefinitionDto) => void run(async () => {
    await api.request(`/api/udf/${d.id}`, { method: 'PUT', body: { label: d.label, required: d.required, options: d.options, isSearchable: d.isSearchable, isActive: !d.isActive, sortOrder: d.sortOrder } }); await defs.reload()
  }, d.isActive ? 'Campo desactivado.' : 'Campo activado.')
  const columns: Column<UdfDefinitionDto>[] = [
    { key: 'entity', header: 'Entidad', value: (d) => d.entity },
    { key: 'key', header: 'Clave', value: (d) => d.key },
    { key: 'label', header: 'Etiqueta', value: (d) => d.label },
    { key: 'type', header: 'Tipo', value: (d) => typeName(d.dataType), render: (d) => `${typeName(d.dataType)}${d.options ? ` (${d.options.join(', ')})` : ''}` },
    { key: 'required', header: 'Obligatorio', value: (d) => (d.required ? 'Sí' : 'No') },
    { key: 'status', header: 'Estado', value: (d) => (d.isActive ? 'Activo' : 'Inactivo'), render: (d) => <Badge color={d.isActive ? 'teal' : 'gray'} variant="light">{d.isActive ? 'Activo' : 'Inactivo'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (d) => manage && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(d)}>{d.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]
  return (
    <Stack>
      <PageHeader title="Campos de usuario">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nuevo campo</Button>}</PageHeader>
      {defs.err && <Alert color="red">{defs.err}</Alert>}
      <Card>
        <DataTable data={defs.data ?? NONE} columns={columns} rowKey={(d) => d.id} loading={defs.loading} empty="Aún no hay campos de usuario." />
        <Text size="xs" c="dimmed" mt="sm">La clave y el tipo no cambian jamás; desactivar un campo conserva sus datos.</Text>
      </Card>
      {adding && <NewField onClose={() => setAdding(false)} onSaved={defs.reload} />}
    </Stack>
  )
}

function NewField({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ entity: '', key: '', label: '', dataType: 'text', required: false, options: '', isSearchable: false })
  const submit = (e: FormEvent) => { e.preventDefault()
    const options = f.dataType === 'list' ? f.options.split(',').map((o) => o.trim()).filter(Boolean) : null
    void run(async () => { await api.request('/api/udf', { method: 'POST', body: { ...f, options, sortOrder: 0 } }); onClose(); await onSaved() }, 'Campo creado.')
  }
  return (
    <Modal opened onClose={onClose} title="Nuevo campo">
      <form onSubmit={submit}><Stack>
        <TextInput label="Entidad" description="Dónde aparece, p. ej. bp.partner" value={f.entity} onChange={(e) => setF({ ...f, entity: e.currentTarget.value })} required data-autofocus />
        <TextInput label="Clave" value={f.key} onChange={(e) => setF({ ...f, key: e.currentTarget.value })} required />
        <TextInput label="Etiqueta" value={f.label} onChange={(e) => setF({ ...f, label: e.currentTarget.value })} required />
        <Select label="Tipo" value={f.dataType} allowDeselect={false} data={TYPES} onChange={(v) => v && setF({ ...f, dataType: v })} />
        {f.dataType === 'list' && <TextInput label="Opciones" description="Separadas por coma" value={f.options} onChange={(e) => setF({ ...f, options: e.currentTarget.value })} required />}
        <Checkbox label="Obligatorio" checked={f.required} onChange={(e) => setF({ ...f, required: e.currentTarget.checked })} />
        <Checkbox label="Buscable" checked={f.isSearchable} onChange={(e) => setF({ ...f, isSearchable: e.currentTarget.checked })} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear campo</Button></Group>
      </Stack></form>
    </Modal>
  )
}
