import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Code, Group, Modal, Stack, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus } from '@tabler/icons-react'
import { Permissions, type ParameterDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { date } from '../../ui/format'
import TaxRegistries from './TaxRegistries'

const NONE: never[] = []

export default function Parameters() {
  const { can } = useSession()
  const params = useFetch<ParameterDto[]>('/api/parameters')
  const [adding, setAdding] = useState(false)
  const columns: Column<ParameterDto>[] = [
    { key: 'key', header: 'Clave', value: (p) => p.key },
    { key: 'from', header: 'Vigente desde', value: (p) => p.validFrom, nowrap: true, render: (p) => date(p.validFrom) },
    { key: 'value', header: 'Valor', value: (p) => p.value },
    { key: 'source', header: 'Fuente', value: (p) => p.source },
  ]
  return (
    <Stack>
      <PageHeader title="Parámetros con vigencia">{can(Permissions.SettingsManage) && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Registrar vigencia</Button>}</PageHeader>
      {params.err && <Alert color="red">{params.err}</Alert>}
      <Card>
        <DataTable data={params.data ?? NONE} columns={columns} rowKey={(p) => p.key + p.validFrom} loading={params.loading} pageSize={25} />
        <Text size="xs" c="dimmed" mt="sm">Los parámetros no se editan: una corrección es una vigencia nueva con su fuente.</Text>
        <Text size="xs" c="dimmed">Si SUNAT designó a la empresa agente de retención o de percepción, registre <Code>tax.retention_agent</Code> o <Code>tax.perception_agent</Code> con valor <Code>true</Code>.</Text>
      </Card>
      <TaxRegistries />
      {adding && <NewParameter onClose={() => setAdding(false)} onSaved={params.reload} />}
    </Stack>
  )
}

function NewParameter({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ key: '', value: '', source: '' })
  const [from, setFrom] = useState<string | null>(todayPe())
  const submit = (e: FormEvent) => { e.preventDefault(); if (!from) return; void run(async () => {
    await api.request('/api/parameters', { method: 'POST', body: { ...f, validFrom: from } }); onClose(); await onSaved()
  }, 'Vigencia registrada.') }
  return (
    <Modal opened onClose={onClose} title="Registrar vigencia">
      <form onSubmit={submit}><Stack>
        <TextInput label="Clave" placeholder="clave.parametro" value={f.key} onChange={(e) => setF({ ...f, key: e.currentTarget.value })} required data-autofocus />
        <DateInput label="Vigente desde" value={from} onChange={setFrom} valueFormat="DD/MM/YYYY" required />
        <TextInput label="Valor" value={f.value} onChange={(e) => setF({ ...f, value: e.currentTarget.value })} required />
        <TextInput label="Fuente" description="Norma o decisión que lo respalda" value={f.source} onChange={(e) => setF({ ...f, source: e.currentTarget.value })} minLength={3} required />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Registrar</Button></Group>
      </Stack></form>
    </Modal>
  )
}
