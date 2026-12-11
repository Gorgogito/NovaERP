import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Checkbox, Group, Modal, Select, Stack, Text, TextInput } from '@mantine/core'
import { modals } from '@mantine/modals'
import { IconPlus } from '@tabler/icons-react'
import { AccPerms, type AccountDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'

const NONE: never[] = []

export default function Accounts() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const accounts = useFetch<AccountDto[]>('/api/accounting/accounts')
  const [adding, setAdding] = useState(false)
  const manage = can(AccPerms.AccountsManage)
  const toggle = (a: AccountDto) => void run(async () => {
    await api.request(`/api/accounting/accounts/${a.code}`, { method: 'PUT', body: { name: a.name, isActive: !a.isActive } }); await accounts.reload()
  }, a.isActive ? 'Cuenta desactivada.' : 'Cuenta activada.')
  const loadTemplate = () => modals.openConfirmModal({
    title: 'Cargar plantilla inicial', children: <Text size="sm">Agrega las cuentas de la plantilla que aún no existan. Es reducida y no está validada: debe revisarla un contador antes de uso real.</Text>,
    labels: { confirm: 'Cargar plantilla', cancel: 'Cancelar' },
    onConfirm: () => void run(async () => { await api.request('/api/accounting/accounts/load-template', { method: 'POST' }); await accounts.reload() }, 'Plantilla cargada.'),
  })

  const columns: Column<AccountDto>[] = [
    { key: 'code', header: 'Código', value: (a) => a.code, nowrap: true },
    { key: 'name', header: 'Nombre', value: (a) => a.name },
    { key: 'nature', header: 'Naturaleza', value: (a) => (a.nature === 'debit' ? 'Deudora' : 'Acreedora') },
    { key: 'type', header: 'Tipo', value: (a) => (a.isPosting ? 'Detalle' : 'Agrupadora') },
    { key: 'status', header: 'Estado', value: (a) => (a.isActive ? 'Activa' : 'Inactiva'), render: (a) => <Badge color={a.isActive ? 'teal' : 'gray'} variant="light">{a.isActive ? 'Activa' : 'Inactiva'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (a) => manage && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(a)}>{a.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]

  return (
    <Stack>
      <PageHeader title="Plan de cuentas">
        {manage && <Button variant="default" onClick={loadTemplate}>Cargar plantilla inicial</Button>}
        {manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva cuenta</Button>}
      </PageHeader>
      {accounts.err && <Alert color="red">{accounts.err}</Alert>}
      <Card>
        <DataTable data={accounts.data ?? NONE} columns={columns} rowKey={(a) => a.code} loading={accounts.loading} pageSize={25} empty="No hay cuentas. Cargue la plantilla inicial o cree la primera." />
      </Card>
      {adding && <NewAccount onClose={() => setAdding(false)} onSaved={accounts.reload} />}
    </Stack>
  )
}

function NewAccount({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ code: '', name: '', nature: 'debit', isPosting: true })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/accounting/accounts', { method: 'POST', body: f }); onClose(); await onSaved()
  }, 'Cuenta creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva cuenta">
      <form onSubmit={submit}><Stack>
        <TextInput label="Código" description="De 2 a 12 dígitos" value={f.code} onChange={(e) => setF({ ...f, code: e.currentTarget.value })} pattern="[0-9]{2,12}" required data-autofocus />
        <TextInput label="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.currentTarget.value })} required />
        <Select label="Naturaleza" value={f.nature} allowDeselect={false} onChange={(v) => v && setF({ ...f, nature: v })} data={[{ value: 'debit', label: 'Deudora' }, { value: 'credit', label: 'Acreedora' }]} />
        <Checkbox label="Admite asientos" checked={f.isPosting} onChange={(e) => setF({ ...f, isPosting: e.currentTarget.checked })} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear cuenta</Button></Group>
      </Stack></form>
    </Modal>
  )
}
