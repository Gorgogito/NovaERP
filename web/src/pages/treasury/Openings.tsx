import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Group, NumberInput, Select, SimpleGrid, Stack, Tabs, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { PurPerms, SalesPerms, TreasuryPerms, type CashAccountDto, type OpeningDto, type PartnerSummary, type SetupStatus } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { RecordBadge } from '../purchasing/labels'

const NONE: never[] = []
const emptyDoc = { kind: 'receivable', partnerId: '', docType: '01', number: '', accountCode: '' }

/** Saldos al empezar a usar el sistema: deudas por documento y saldo de caja y bancos, contra la cuenta puente de apertura. */
export default function Openings() {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const openings = useFetch<OpeningDto[]>('/api/treasury/openings')
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const customers = useFetch<PartnerSummary[]>('/api/masterdata/partners?role=customer&take=200')
  const suppliers = useFetch<PartnerSummary[]>('/api/masterdata/partners?role=supplier&take=200')
  const [day, setDay] = useState<string | null>(todayPe())
  const [doc, setDoc] = useState(emptyDoc)
  const [issued, setIssued] = useState<string | null>(null)
  const [due, setDue] = useState<string | null>(null)
  const [amount, setAmount] = useState<number | string>('')
  const [bank, setBank] = useState<{ accountId: string | null; amount: number | string }>({ accountId: null, amount: '' })
  const [voiding, setVoiding] = useState<OpeningDto | null>(null)
  const set = (p: Partial<typeof emptyDoc>) => setDoc((d) => ({ ...d, ...p }))
  // La cuenta propuesta es la que la empresa configuró en ventas o en compras (depende de su plan de cuentas).
  const sales = useFetch<SetupStatus>(can(SalesPerms.Read) ? '/api/sales/setup' : null)
  const purchases = useFetch<SetupStatus>(can(PurPerms.Read) ? '/api/purchasing/setup' : null)
  const configured = (setup: SetupStatus | null, key: string) => setup?.items.find((i) => i.key === key)?.currentValue
  const accountCode = doc.accountCode || (doc.kind === 'receivable' ? configured(sales.data, 'sales.account.receivable') ?? '1212' : configured(purchases.data, 'purchase.account.payable') ?? '4212')
  const partners = (doc.kind === 'receivable' ? customers.data : suppliers.data) ?? []

  const post = (path: string, body: unknown, done: string, after: () => void) => void run(async () => {
    await api.request(path, { method: 'POST', body }); after(); await openings.reload()
  }, done)
  const saveDoc = (e: FormEvent) => { e.preventDefault()
    post('/api/treasury/openings/documents', { ...doc, accountCode, date: day, issueDate: issued, dueDate: due, amount: Number(amount), counterAccountCode: null },
      `Saldo de ${doc.number} registrado.`, () => { set({ number: '' }); setAmount('') })
  }
  const saveBank = (e: FormEvent) => { e.preventDefault()
    post(`/api/treasury/accounts/${bank.accountId}/opening`, { date: day, amount: Number(bank.amount), counterAccountCode: null }, 'Saldo de la cuenta registrado.', () => setBank({ accountId: null, amount: '' }))
  }

  const columns: Column<OpeningDto>[] = [
    { key: 'date', header: 'Fecha', value: (o) => o.date, render: (o) => date(o.date) },
    { key: 'type', header: 'Tipo', value: (o) => (o.accountId ? 'Caja o banco' : 'Documento') },
    { key: 'amount', header: 'Importe', numeric: true, value: (o) => o.amount, render: (o) => money(o.amount) },
    { key: 'entry', header: 'Asiento', value: (o) => o.journalNumber },
    { key: 'status', header: 'Estado', value: (o) => (o.isReversed ? 'Anulado' : 'Registrado'), render: (o) => <RecordBadge reversed={o.isReversed} /> },
    { key: 'actions', header: '', value: () => '', render: (o) => !o.isReversed && <Button size="compact-sm" variant="subtle" color="red" onClick={() => setVoiding(o)}>Anular</Button> },
  ]

  return (
    <Stack>
      <PageHeader title="Saldos iniciales" />
      <Text size="sm" c="dimmed">Se registran contra la cuenta 591; no generan ventas, compras, IGV ni stock.</Text>
      {openings.err && <Alert color="red">{openings.err}</Alert>}
      {can(TreasuryPerms.Setup) && <Card>
        <DateInput label="Fecha de apertura" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required maw={220} mb="md" />
        <Tabs defaultValue="document">
          <Tabs.List mb="md"><Tabs.Tab value="document">Documento pendiente</Tabs.Tab><Tabs.Tab value="bank">Saldo de caja o banco</Tabs.Tab></Tabs.List>
          <Tabs.Panel value="document">
            <form onSubmit={saveDoc}><Stack>
              <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
                <Select label="Tipo de saldo" value={doc.kind} allowDeselect={false} data={[{ value: 'receivable', label: 'Por cobrar' }, { value: 'payable', label: 'Por pagar' }]}
                  onChange={(v) => v && set({ kind: v, partnerId: '', accountCode: '' })} />
                <Select label="Tercero" searchable required value={doc.partnerId || null} onChange={(v) => set({ partnerId: v ?? '' })} data={partners.filter((p) => p.isActive).map((p) => ({ value: p.id, label: p.legalName }))} />
                <Select label="Comprobante" value={doc.docType} allowDeselect={false} onChange={(v) => v && set({ docType: v })}
                  data={[{ value: '01', label: 'Factura' }, { value: '03', label: 'Boleta' }, { value: '02', label: 'Recibo por honorarios' }, { value: '00', label: 'Otro' }]} />
                <TextInput label="Serie y número" value={doc.number} onChange={(e) => set({ number: e.currentTarget.value.toUpperCase() })} maxLength={30} required />
                <DateInput label="Emisión" value={issued} onChange={setIssued} maxDate={day ?? undefined} valueFormat="DD/MM/YYYY" required />
                <DateInput label="Vencimiento" value={due} onChange={setDue} minDate={issued ?? undefined} valueFormat="DD/MM/YYYY" required />
                <NumberInput label="Saldo pendiente" value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls required />
                <TextInput label="Cuenta contable" value={accountCode} onChange={(e) => set({ accountCode: e.currentTarget.value })} required />
              </SimpleGrid>
              <Group justify="flex-end"><Button type="submit" loading={busy}>Registrar documento</Button></Group>
            </Stack></form>
          </Tabs.Panel>
          <Tabs.Panel value="bank">
            <form onSubmit={saveBank}><Group align="flex-end">
              <Select label="Caja o banco" required value={bank.accountId} onChange={(v) => setBank({ ...bank, accountId: v })} data={(accounts.data ?? []).filter((a) => a.isActive).map((a) => ({ value: a.id, label: `${a.code} · ${a.name}` }))} />
              <NumberInput label="Saldo inicial" value={bank.amount} onChange={(v) => setBank({ ...bank, amount: v })} decimalScale={2} thousandSeparator="," hideControls required />
              <Button type="submit" loading={busy} disabled={!bank.accountId}>Registrar saldo</Button>
            </Group></form>
          </Tabs.Panel>
        </Tabs>
      </Card>}
      <Card>
        <DataTable data={openings.data ?? NONE} columns={columns} rowKey={(o) => o.id} loading={openings.loading} empty="No hay saldos iniciales registrados." />
      </Card>
      {voiding && <ReasonModal title="Anular el saldo inicial" busy={busy} onClose={() => setVoiding(null)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/treasury/openings/${voiding.id}/reverse`, { method: 'POST', body: { reason } }); await openings.reload() }, 'Saldo inicial anulado.')} />}
    </Stack>
  )
}
