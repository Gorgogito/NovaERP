import { useMemo, useState } from 'react'
import { Alert, Anchor, Button, Card, SegmentedControl, Stack, Tabs } from '@mantine/core'
import { IconPlus, IconSettings } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { PurPerms, type ExpenseDto, type PurchaseInvoiceSummary, type PurchaseOrderSummary } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { EXPENSE_DOC, PurchaseBadge, RecordBadge, SUPPLIER_DOC } from './labels'

const NONE: never[] = []
type Tab = 'orders' | 'invoices' | 'expenses'
const PATHS: Record<Tab, string> = { orders: '/compras', invoices: '/compras/facturas', expenses: '/compras/gastos' }

const orderColumns: Column<PurchaseOrderSummary>[] = [
  { key: 'number', header: 'Número', value: (o) => o.number, render: (o) => <Anchor component={Link} to={`/compras/ordenes/${o.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{o.number}</Anchor> },
  { key: 'partner', header: 'Proveedor', value: (o) => o.partnerName },
  { key: 'date', header: 'Fecha', value: (o) => o.issueDate, render: (o) => date(o.issueDate) },
  { key: 'status', header: 'Estado', value: (o) => o.status, render: (o) => <PurchaseBadge status={o.status} /> },
  { key: 'total', header: 'Total', numeric: true, value: (o) => o.total, render: (o) => money(o.total, o.currencyCode) },
]

const invoiceColumns: Column<PurchaseInvoiceSummary>[] = [
  { key: 'number', header: 'Número', value: (i) => i.number, render: (i) => <Anchor component={Link} to={`/compras/facturas/${i.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{i.number}</Anchor> },
  { key: 'type', header: 'Tipo', value: (i) => (i.isAdvance ? 'Anticipo' : SUPPLIER_DOC[i.docTypeCode] ?? i.docTypeCode) },
  { key: 'partner', header: 'Proveedor', value: (i) => i.partnerName },
  { key: 'date', header: 'Emisión', value: (i) => i.issueDate, render: (i) => date(i.issueDate) },
  { key: 'due', header: 'Vence', value: (i) => i.dueDate, render: (i) => date(i.dueDate) },
  { key: 'status', header: 'Estado', value: (i) => (i.isReversed ? 'Anulado' : 'Registrado'), render: (i) => <RecordBadge reversed={i.isReversed} feminine={i.docTypeCode === '01'} /> },
  { key: 'total', header: 'Total', numeric: true, value: (i) => i.total, render: (i) => money(i.total, i.currencyCode) },
]

export default function PurchasingList({ tab }: { tab: Tab }) {
  const { can, api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const orders = useFetch<PurchaseOrderSummary[]>(tab === 'orders' ? '/api/purchasing/orders?take=200' : null)
  const invoices = useFetch<PurchaseInvoiceSummary[]>(tab === 'invoices' ? '/api/purchasing/invoices?take=200' : null)
  const expenses = useFetch<ExpenseDto[]>(tab === 'expenses' ? '/api/purchasing/expenses' : null)
  const [status, setStatus] = useState('all')
  const [voiding, setVoiding] = useState<ExpenseDto | null>(null)
  const filtered = useMemo(() => (orders.data ?? NONE).filter((o: PurchaseOrderSummary) => status === 'all' || o.status === status), [orders.data, status])
  const err = orders.err ?? invoices.err ?? expenses.err

  const expenseColumns = useMemo((): Column<ExpenseDto>[] => [
    { key: 'number', header: 'Número', value: (x) => x.number },
    { key: 'type', header: 'Tipo', value: (x) => EXPENSE_DOC[x.docTypeCode] ?? x.docTypeCode },
    { key: 'partner', header: 'Proveedor', value: (x) => x.partnerName },
    { key: 'date', header: 'Emisión', value: (x) => x.issueDate, render: (x) => date(x.issueDate) },
    { key: 'account', header: 'Cuenta', value: (x) => x.accountCode },
    { key: 'total', header: 'Total', numeric: true, value: (x) => x.total, render: (x) => money(x.total) },
    { key: 'withholding', header: 'Retención', numeric: true, value: (x) => x.withholding, render: (x) => (x.withholding ? money(x.withholding) : '—') },
    { key: 'status', header: 'Estado', value: (x) => (x.isReversed ? 'Anulado' : 'Registrado'), render: (x) => <RecordBadge reversed={x.isReversed} /> },
    { key: 'actions', header: '', value: () => '', render: (x) => !x.isReversed && can(PurPerms.Reverse) &&
      <Button size="compact-sm" variant="subtle" color="red" onClick={() => setVoiding(x)}>Anular</Button> },
  ], [can])

  return (
    <Stack>
      <PageHeader title="Compras">
        {tab === 'expenses'
          ? can(PurPerms.Bill) && <Button component={Link} to="/compras/gastos/nuevo" leftSection={<IconPlus size={16} />}>Nuevo gasto</Button>
          : can(PurPerms.Manage) && <Button component={Link} to="/compras/ordenes/nueva" leftSection={<IconPlus size={16} />}>Nueva orden de compra</Button>}
        <Button component={Link} to="/compras/configuracion" variant="default" leftSection={<IconSettings size={16} />}>Configuración</Button>
      </PageHeader>
      {err && <Alert color="red">{err}</Alert>}
      <Tabs value={tab} onChange={(v) => v && navigate(PATHS[v as Tab])}>
        <Tabs.List>
          <Tabs.Tab value="orders">Órdenes de compra</Tabs.Tab><Tabs.Tab value="invoices">Facturas de proveedores</Tabs.Tab><Tabs.Tab value="expenses">Gastos sin orden</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      <Card>
        {tab === 'orders' && <DataTable key="orders" data={filtered} columns={orderColumns} rowKey={(o) => o.id} onRowClick={(o) => navigate(`/compras/ordenes/${o.id}`)} loading={orders.loading}
          empty="No hay órdenes de compra. Cree la primera con «Nueva orden de compra»."
          toolbar={<SegmentedControl value={status} onChange={setStatus} size="xs" data={[{ value: 'all', label: 'Todas' }, { value: 'draft', label: 'Borrador' },
            { value: 'pending_approval', label: 'Por aprobar' }, { value: 'confirmed', label: 'Abiertas' }, { value: 'closed', label: 'Cerradas' }]} />} />}
        {tab === 'invoices' && <DataTable key="invoices" data={invoices.data ?? NONE} columns={invoiceColumns} rowKey={(i) => i.id} onRowClick={(i) => navigate(`/compras/facturas/${i.id}`)}
          loading={invoices.loading} empty="Todavía no se registró ninguna factura. Se registran desde la orden de compra." />}
        {tab === 'expenses' && <DataTable key="expenses" data={expenses.data ?? NONE} columns={expenseColumns} rowKey={(x) => x.id} loading={expenses.loading}
          empty="No hay gastos registrados." />}
      </Card>
      {voiding && <ReasonModal title={`Anular el gasto ${voiding.number}`} busy={busy} onClose={() => setVoiding(null)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/purchasing/expenses/${voiding.id}/reverse`, { method: 'POST', body: { reason } }); await expenses.reload() }, 'Gasto anulado.')} />}
    </Stack>
  )
}
