import { useMemo, useState } from 'react'
import { ActionIcon, Alert, Badge, Button, Card, Checkbox, Group, Menu, Modal, NumberInput, Select, Stack, Tabs, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { notifications } from '@mantine/notifications'
import { IconCash, IconDots } from '@tabler/icons-react'
import { Link, useSearchParams } from 'react-router'
import { EDOC_STATUS, TreasuryPerms, type AgingRow, type CashAccountDto, type OpenItemDto, type PaymentSummary } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch, useList } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { docName, KINDS, type Kind } from './labels'

const NONE: never[] = []

const agingColumns: Column<AgingRow>[] = [
  { key: 'partner', header: 'Tercero', value: (a) => (a.currencyCode === 'PEN' ? a.partnerName : `${a.partnerName} · ${a.currencyCode}`) },
  ...([['current', 'Por vencer'], ['days1To30', '1–30'], ['days31To60', '31–60'], ['days61To90', '61–90'], ['over90', 'Más de 90'], ['total', 'Total']] as const)
    .map(([key, header]): Column<AgingRow> => ({ key, header, numeric: true, value: (a) => a[key], render: (a) => money(a[key], a.currencyCode) })),
]

/** Documentos por cobrar o por pagar, antigüedad de saldos y movimientos ya registrados. */
export default function OpenItems({ kind }: { kind: Kind }) {
  const { can } = useSession()
  const [params, setParams] = useSearchParams()
  const tab = params.get('ver') ?? 'pendientes'
  const text = KINDS[kind]
  const mayPay = can(kind === 'receivable' ? TreasuryPerms.Collect : TreasuryPerms.Pay)

  return (
    <Stack>
      <PageHeader title={text.title}>
        {kind === 'payable' && mayPay && <ImportPerception />}
      </PageHeader>
      <Tabs value={tab} onChange={(v) => setParams(v === 'pendientes' || !v ? {} : { ver: v })}>
        <Tabs.List>
          <Tabs.Tab value="pendientes">Pendientes</Tabs.Tab><Tabs.Tab value="antiguedad">Antigüedad de saldos</Tabs.Tab>
          <Tabs.Tab value="registrados">{text.noun}s registrados</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {tab === 'pendientes' && <Pending key={kind} kind={kind} mayPay={mayPay} />}
      {tab === 'antiguedad' && <Aging kind={kind} />}
      {tab === 'registrados' && <Payments key={kind} kind={kind} />}
    </Stack>
  )
}

function Pending({ kind, mayPay }: { kind: Kind; mayPay: boolean }) {
  const items = useFetch<OpenItemDto[]>(`/api/treasury/open-items?kind=${kind}`)
  const [chosen, setChosen] = useState<string[]>([])
  const text = KINDS[kind]
  const toggle = (i: OpenItemDto) => { if (mayPay && !i.onHold) setChosen((c) => (c.includes(i.id) ? c.filter((x) => x !== i.id) : [...c, i.id])) }

  const columns: Column<OpenItemDto>[] = [
    { key: 'pick', header: '', value: () => '', render: (i) => mayPay && !i.onHold && <Checkbox aria-label={`Elegir ${i.number}`} checked={chosen.includes(i.id)} onClick={(e) => e.stopPropagation()} onChange={() => toggle(i)} /> },
    { key: 'doc', header: 'Documento', value: docName, nowrap: true },
    { key: 'partner', header: text.partner, value: (i) => i.partnerName },
    { key: 'due', header: 'Vence', nowrap: true, value: (i) => i.dueDate, render: (i) => date(i.dueDate) },
    { key: 'overdue', header: 'Atraso (días)', numeric: true, value: (i) => i.daysOverdue, render: (i) => (i.daysOverdue ? <Badge color="red" variant="light">{i.daysOverdue}</Badge> : '—') },
    { key: 'amount', header: 'Importe', numeric: true, value: (i) => i.amount + i.adjusted, render: (i) => money(i.amount + i.adjusted, i.currencyCode) },
    { key: 'balance', header: 'Saldo', numeric: true, value: (i) => i.balance, render: (i) => <>
      {money(i.balance, i.currencyCode)}
      {i.balance < 0 && <Text size="xs" c="dimmed">a favor</Text>}
      {i.onHold && <Text size="xs" c="orange">anulación en curso</Text>}
    </> },
  ]
  // La columna de detracción solo aparece si algún documento la tiene pendiente.
  if (items.data?.some((i) => i.detractionPending > 0))
    columns.push({ key: 'detraction', header: 'Detracción', numeric: true, value: (i) => i.detractionPending, render: (i) => (i.detractionPending > 0 ? money(i.detractionPending) : '—') })

  return (
    <Card>
      {items.err && <Alert color="red" mb="sm">{items.err}</Alert>}
      <DataTable data={items.data ?? NONE} columns={columns} rowKey={(i) => i.id} onRowClick={toggle} loading={items.loading} empty="No hay documentos con saldo."
        toolbar={mayPay && <Group gap="sm">
          <Text size="sm" c="dimmed">{chosen.length ? `${chosen.length} elegido${chosen.length === 1 ? '' : 's'}` : 'Elija los documentos'}</Text>
          {chosen.length
            ? <Button component={Link} to={`${text.base}/nuevo?ids=${chosen.join(',')}`} leftSection={<IconCash size={16} />}>{text.verb}</Button>
            : <Button disabled leftSection={<IconCash size={16} />}>{text.verb}</Button>}
        </Group>} />
    </Card>
  )
}

function Aging({ kind }: { kind: Kind }) {
  const aging = useFetch<AgingRow[]>(`/api/treasury/aging?kind=${kind}`)
  return (
    <Card>
      {aging.err && <Alert color="red" mb="sm">{aging.err}</Alert>}
      <DataTable data={aging.data ?? NONE} columns={agingColumns} rowKey={(a) => `${a.partnerId}-${a.currencyCode}`} loading={aging.loading} empty="No hay saldos pendientes." />
    </Card>
  )
}

function Payments({ kind }: { kind: Kind }) {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const payments = useList<PaymentSummary>(`/api/treasury/payments?kind=${kind}`)
  const [reversing, setReversing] = useState<PaymentSummary | null>(null)
  const reconcile = (p: PaymentSummary) => void run(async () => {
    await api.request(`/api/treasury/payments/${p.id}/reconcile`, { method: 'POST', body: { date: p.reconciledOn ? null : todayPe() } })
    await payments.reload()
  }, p.reconciledOn ? 'Movimiento desconciliado.' : 'Movimiento conciliado.')
  const reverse = (p: PaymentSummary, reason: string) => run(async () => {
    const r = await api.request<PaymentSummary>(`/api/treasury/payments/${p.id}/reverse`, { method: 'POST', body: { reason } })
    notifications.show(r.isReversed
      ? { color: 'teal', message: 'Movimiento revertido.' }
      : { color: 'blue', message: 'Se presentó el resumen de reversiones: se revertirá cuando SUNAT/OSE lo acepte (vea «Facturación electrónica»).', autoClose: 10000 })
    await payments.reload()
  })

  const columns: Column<PaymentSummary>[] = [
    { key: 'number', header: 'Número', nowrap: true, value: (p) => p.number },
    { key: 'date', header: 'Fecha', nowrap: true, value: (p) => p.date, render: (p) => date(p.date) },
    { key: 'partner', header: 'Tercero', value: (p) => p.partnerName },
    { key: 'account', header: 'Cuenta', value: (p) => p.accountName },
    { key: 'amount', header: 'Importe', numeric: true, value: (p) => p.amount, render: (p) => money(p.amount, p.currencyCode) },
    { key: 'entry', header: 'Asiento', nowrap: true, value: (p) => p.journalNumber },
    { key: 'reconciled', header: 'Conciliado', value: (p) => p.reconciledOn ?? '', render: (p) => date(p.reconciledOn) },
    { key: 'actions', header: '', sortable: false, value: () => '', render: (p) => {
      if (p.isReversed) return <Badge color="gray" variant="light">Revertido</Badge>
      const mayReconcile = can(TreasuryPerms.Reconcile), mayReverse = can(TreasuryPerms.Reverse) && !p.reconciledOn
      return (mayReconcile || mayReverse) && <Menu position="bottom-end" withinPortal>
        <Menu.Target><ActionIcon variant="subtle" color="gray" aria-label={`Acciones de ${p.number}`}><IconDots size={18} /></ActionIcon></Menu.Target>
        <Menu.Dropdown>
          {mayReconcile && <Menu.Item onClick={() => reconcile(p)}>{p.reconciledOn ? 'Desconciliar' : 'Conciliar'}</Menu.Item>}
          {mayReverse && <Menu.Item color="red" onClick={() => setReversing(p)}>Revertir</Menu.Item>}
        </Menu.Dropdown>
      </Menu>
    } },
  ]
  // El comprobante de retención o percepción solo ocupa columna si alguno lo tiene.
  if (payments.rows.some((p) => p.electronicNumber))
    columns.splice(columns.length - 2, 0, { key: 'regime', header: 'Ret./percep.', sortable: false, value: (p) => p.electronicNumber ?? '', render: (p) => (p.electronicNumber
      ? `${p.electronicNumber} (${p.isReversed && p.electronicStatus === 'accepted' ? 'Anulado' : EDOC_STATUS[p.electronicStatus ?? ''] ?? p.electronicStatus})` : '—') })

  return (
    <Card>
      {payments.err && <Alert color="red" mb="sm">{payments.err}</Alert>}
      <DataTable data={payments.rows} server={payments.server} columns={columns} rowKey={(p) => p.id} loading={payments.loading} empty="Todavía no hay movimientos." />
      {reversing && <ReasonModal title={`Revertir ${reversing.number}`} busy={busy} onClose={() => setReversing(null)} onConfirm={(reason) => reverse(reversing, reason)} />}
    </Card>
  )
}

/** Percepción del IGV pagada en la aduana al importar. No cancela ningún documento de proveedor. */
function ImportPerception() {
  const [open, setOpen] = useState(false)
  return <>
    <Button variant="default" onClick={() => setOpen(true)}>Percepción de importación</Button>
    {open && <ImportPerceptionModal onClose={() => setOpen(false)} />}
  </>
}

function ImportPerceptionModal({ onClose }: { onClose: () => void }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const [damNumber, setDamNumber] = useState('')
  const [amount, setAmount] = useState<number | string>('')
  const [accountId, setAccountId] = useState<string | null>(null)
  const [day, setDay] = useState<string | null>(todayPe())
  const options = useMemo(() => (accounts.data ?? []).filter((a) => a.isActive).map((a) => ({ value: a.id, label: `${a.code} · ${a.name}` })), [accounts.data])
  return (
    <Modal opened onClose={onClose} title="Percepción de importación">
      <form onSubmit={(e) => { e.preventDefault(); void run(async () => {
        const p = await api.request<PaymentSummary>('/api/treasury/import-perceptions', { method: 'POST', body: { accountId, damNumber, amount: Number(amount), date: day } })
        notifications.show({ color: 'teal', message: `Percepción de importación registrada (${p.number}).` })
        onClose()
      }) }}>
        <Stack>
          <Text size="sm" c="dimmed">Solo para una DAM que no está registrada en Compras. Si lo está, su percepción ya va en la deuda de aduana: páguela desde Pendientes.</Text>
          <TextInput label="Número de DAM" value={damNumber} onChange={(e) => setDamNumber(e.currentTarget.value)} minLength={3} maxLength={40} required data-autofocus />
          <NumberInput label="Percepción pagada" value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls required />
          <Select label="Caja o banco" value={accountId} onChange={setAccountId} data={options} required />
          <DateInput label="Fecha de pago" value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
          <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy} disabled={!accountId}>Registrar</Button></Group>
        </Stack>
      </form>
    </Modal>
  )
}
