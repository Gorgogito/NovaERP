import { useState, type FormEvent } from 'react'
import { Alert, Anchor, Button, Card, Group, Modal, Select, SimpleGrid, Stack, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { notifications } from '@mantine/notifications'
import { IconPlus } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { CURRENCIES, TreasuryPerms, type CashAccountDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'

const NONE: never[] = []
const columns: Column<CashAccountDto>[] = [
  { key: 'code', header: 'Código', value: (a) => a.code, render: (a) => <Anchor component={Link} to={`/caja/${a.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{a.code}</Anchor> },
  { key: 'name', header: 'Nombre', value: (a) => a.name },
  { key: 'kind', header: 'Tipo', value: (a) => (a.kind === 'cash' ? 'Caja' : 'Banco') },
  { key: 'ledger', header: 'Cuenta contable', value: (a) => a.ledgerCode },
  { key: 'number', header: 'Número de cuenta', value: (a) => a.bankAccount ?? '', render: (a) => a.bankAccount ?? '—' },
  { key: 'currency', header: 'Moneda', value: (a) => CURRENCIES[a.currencyCode] ?? a.currencyCode },
]

export default function CashAccounts() {
  const { can } = useSession()
  const navigate = useNavigate()
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const [adding, setAdding] = useState(false)
  const [revaluing, setRevaluing] = useState(false)
  const [reclassifying, setReclassifying] = useState(false)

  return (
    <Stack>
      <PageHeader title="Caja y bancos">
        {can(TreasuryPerms.Setup) && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva cuenta</Button>}
        {can(TreasuryPerms.Reconcile) && <Button variant="default" onClick={() => setRevaluing(true)}>Diferencia de cambio</Button>}
        {can(TreasuryPerms.Reconcile) && <Button variant="default" onClick={() => setReclassifying(true)}>Saldos a favor de clientes</Button>}
      </PageHeader>
      {accounts.err && <Alert color="red">{accounts.err}</Alert>}
      <Card>
        <DataTable data={accounts.data ?? NONE} columns={columns} rowKey={(a) => a.id} onRowClick={(a) => navigate(`/caja/${a.id}`)} loading={accounts.loading} empty="No hay cuentas. Cree la primera con «Nueva cuenta»." />
      </Card>
      {adding && <NewAccount onClose={() => setAdding(false)} onSaved={accounts.reload} />}
      {revaluing && <Revaluation onClose={() => setRevaluing(false)} />}
      {reclassifying && <CustomerCredit onClose={() => setReclassifying(false)} />}
    </Stack>
  )
}

function NewAccount({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [a, setA] = useState({ code: '', name: '', kind: 'bank', ledgerCode: '1041', bankName: '', bankAccount: '', currencyCode: 'PEN' })
  const set = (p: Partial<typeof a>) => setA({ ...a, ...p })
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/treasury/accounts', { method: 'POST', body: { ...a, bankName: a.bankName || null, bankAccount: a.bankAccount || null, isActive: true } })
    onClose(); await onSaved()
  }, 'Cuenta creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva cuenta de caja o banco" size="lg">
      <form onSubmit={submit}><Stack>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <Select label="Tipo" value={a.kind} allowDeselect={false} data={[{ value: 'bank', label: 'Banco' }, { value: 'cash', label: 'Caja' }]}
            onChange={(v) => v && set({ kind: v, ledgerCode: v === 'cash' ? '101' : '1041' })} />
          <Select label="Moneda" value={a.currencyCode} allowDeselect={false} onChange={(v) => v && set({ currencyCode: v })} data={Object.entries(CURRENCIES).map(([value, label]) => ({ value, label }))} />
          <TextInput label="Código" value={a.code} onChange={(e) => set({ code: e.currentTarget.value })} maxLength={12} required data-autofocus />
          <TextInput label="Nombre" value={a.name} onChange={(e) => set({ name: e.currentTarget.value })} required />
          <TextInput label="Cuenta contable" value={a.ledgerCode} onChange={(e) => set({ ledgerCode: e.currentTarget.value })} required />
          {a.kind === 'bank' && <TextInput label="Banco" value={a.bankName} onChange={(e) => set({ bankName: e.currentTarget.value })} />}
          {a.kind === 'bank' && <TextInput label="Número de cuenta" value={a.bankAccount} onChange={(e) => set({ bankAccount: e.currentTarget.value })} />}
        </SimpleGrid>
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Guardar</Button></Group>
      </Stack></form>
    </Modal>
  )
}

/** Ajusta los saldos en moneda extranjera al tipo de cierre y extorna al día siguiente. */
function Revaluation({ onClose }: { onClose: () => void }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [day, setDay] = useState<string | null>(null)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const r = await api.request<{ journalNumber: string; gain: number; loss: number }>('/api/treasury/revaluation', { method: 'POST', body: { date: day } })
    notifications.show({ color: 'teal', autoClose: 10000, message: `Asiento ${r.journalNumber}: ganancia ${money(r.gain)}, pérdida ${money(r.loss)}.` })
    onClose()
  }) }
  return (
    <Modal opened onClose={onClose} title="Diferencia de cambio al cierre">
      <form onSubmit={submit}><Stack>
        <DateInput label="Fecha de cierre" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
        <Text size="sm" c="dimmed">Ajusta los saldos en moneda extranjera al tipo de cambio del cierre y extorna el ajuste al día siguiente.</Text>
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy} disabled={!day}>Registrar ajuste</Button></Group>
      </Stack></form>
    </Modal>
  )
}

/** Presenta como pasivo los saldos acreedores de clientes al cierre y los extorna al día siguiente. */
function CustomerCredit({ onClose }: { onClose: () => void }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [day, setDay] = useState<string | null>(null)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const r = await api.request<{ journalNumber: string; total: number; documents: number }>('/api/treasury/customer-credit-reclassification', { method: 'POST', body: { date: day } })
    notifications.show({ color: 'teal', autoClose: 10000, message: `Asiento ${r.journalNumber}: ${money(r.total)} en ${r.documents} documento(s).` })
    onClose()
  }) }
  return (
    <Modal opened onClose={onClose} title="Saldos a favor de clientes al cierre">
      <form onSubmit={submit}><Stack>
        <DateInput label="Fecha de cierre" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
        <Text size="sm" c="dimmed">Un cliente con saldo a favor (por ejemplo, por una nota de crédito sobre una factura ya cobrada) queda como pasivo en la cuenta 4699, o en la del parámetro sales.account.customer_credit, y el asiento se extorna al día siguiente.</Text>
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy} disabled={!day}>Registrar reclasificación</Button></Group>
      </Stack></form>
    </Modal>
  )
}
