import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Modal, NumberInput, Stack, Text, TextInput } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type NumberSeriesDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Series() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const series = useFetch<NumberSeriesDto[]>('/api/number-series')
  const [adding, setAdding] = useState(false)
  const manage = can(Permissions.SettingsManage)
  const toggle = (s: NumberSeriesDto) => void run(async () => {
    await api.request(`/api/number-series/${s.id}`, { method: 'PUT', body: { nextNumber: s.nextNumber, isActive: !s.isActive } }); await series.reload()
  }, s.isActive ? 'Serie desactivada.' : 'Serie activada.')
  const columns: Column<NumberSeriesDto>[] = [
    { key: 'doc', header: 'Documento', value: (s) => s.documentType },
    { key: 'code', header: 'Serie', value: (s) => s.code, nowrap: true },
    { key: 'next', header: 'Siguiente', value: (s) => s.nextNumber, numeric: true },
    { key: 'status', header: 'Estado', value: (s) => (s.isActive ? 'Activa' : 'Inactiva'), render: (s) => <Badge color={s.isActive ? 'teal' : 'gray'} variant="light">{s.isActive ? 'Activa' : 'Inactiva'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (s) => manage && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(s)}>{s.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]
  return (
    <Stack>
      <PageHeader title="Series de numeración">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva serie</Button>}</PageHeader>
      {series.err && <Alert color="red">{series.err}</Alert>}
      <Card>
        <DataTable data={series.data ?? NONE} columns={columns} rowKey={(s) => s.id} loading={series.loading} />
        <Text size="xs" c="dimmed" mt="sm">El contador solo puede avanzar: retroceder repetiría números ya emitidos.</Text>
      </Card>
      {adding && <NewSeries onClose={() => setAdding(false)} onSaved={series.reload} />}
    </Stack>
  )
}

function NewSeries({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState<{ documentType: string; code: string; startNumber: number | string }>({ documentType: '', code: '', startNumber: 1 })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/number-series', { method: 'POST', body: { ...f, code: f.code.toUpperCase(), startNumber: Number(f.startNumber) } }); onClose(); await onSaved()
  }, 'Serie creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva serie">
      <form onSubmit={submit}><Stack>
        <TextInput label="Tipo de documento" placeholder="sales.invoice" value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.currentTarget.value })} required data-autofocus />
        <TextInput label="Serie" placeholder="F001" maxLength={10} value={f.code} onChange={(e) => setF({ ...f, code: e.currentTarget.value.toUpperCase() })} required />
        <NumberInput label="Primer número" value={f.startNumber} min={1} allowDecimal={false} onChange={(v) => setF({ ...f, startNumber: v })} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear serie</Button></Group>
      </Stack></form>
    </Modal>
  )
}
