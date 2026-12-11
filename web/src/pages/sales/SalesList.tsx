import { useState } from 'react'
import { Alert, Anchor, Button, Card, SegmentedControl, Stack, Tabs } from '@mantine/core'
import { IconPlus, IconSettings } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { DOC_NAME, SalesPerms, type InvoiceSummary, type OrderSummary } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useList } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { ORDER_TYPE, OrderBadge } from './labels'

const orderColumns: Column<OrderSummary>[] = [
  { key: 'number', header: 'Número', value: (o) => o.number, render: (o) => <Anchor component={Link} to={`/ventas/pedidos/${o.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{o.number}</Anchor> },
  { key: 'type', header: 'Tipo', value: (o) => ORDER_TYPE[o.docType] ?? o.docType },
  { key: 'partner', header: 'Cliente', value: (o) => o.partnerName },
  { key: 'date', header: 'Fecha', value: (o) => o.issueDate, render: (o) => date(o.issueDate) },
  { key: 'status', header: 'Estado', value: (o) => o.status, render: (o) => <OrderBadge status={o.status} /> },
  { key: 'total', header: 'Total', numeric: true, value: (o) => o.total, render: (o) => money(o.total, o.currencyCode) },
]

const invoiceColumns: Column<InvoiceSummary>[] = [
  { key: 'number', header: 'Número', value: (i) => i.number, render: (i) => <Anchor component={Link} to={`/ventas/comprobantes/${i.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{i.number}</Anchor> },
  { key: 'type', header: 'Tipo', value: (i) => DOC_NAME[i.docTypeCode] ?? i.docTypeCode },
  { key: 'partner', header: 'Cliente', value: (i) => i.partnerName },
  { key: 'date', header: 'Fecha', value: (i) => i.issueDate, render: (i) => date(i.issueDate) },
  { key: 'total', header: 'Total', numeric: true, value: (i) => i.total, render: (i) => money(i.total, i.currencyCode) },
]

export default function SalesList({ tab }: { tab: 'orders' | 'invoices' }) {
  const { can } = useSession()
  const navigate = useNavigate()
  const [status, setStatus] = useState('all')
  const orders = useList<OrderSummary>(tab === 'orders' ? `/api/sales/orders${status === 'all' ? '' : `?status=${status}`}` : null)
  const invoices = useList<InvoiceSummary>(tab === 'invoices' ? '/api/sales/invoices' : null)
  const err = orders.err ?? invoices.err

  return (
    <Stack>
      <PageHeader title="Ventas">
        {can(SalesPerms.Manage) && <Button component={Link} to="/ventas/pedidos/nuevo" leftSection={<IconPlus size={16} />}>Nuevo pedido</Button>}
        <Button component={Link} to="/ventas/configuracion" variant="default" leftSection={<IconSettings size={16} />}>Configuración</Button>
      </PageHeader>
      {err && <Alert color="red">{err}</Alert>}
      <Tabs value={tab} onChange={(v) => navigate(v === 'invoices' ? '/ventas/comprobantes' : '/ventas')}>
        <Tabs.List><Tabs.Tab value="orders">Pedidos y cotizaciones</Tabs.Tab><Tabs.Tab value="invoices">Facturas y boletas</Tabs.Tab></Tabs.List>
      </Tabs>
      <Card>
        {tab === 'orders'
          ? <DataTable key="orders" data={orders.rows} server={orders.server} columns={orderColumns} rowKey={(o) => o.id} onRowClick={(o) => navigate(`/ventas/pedidos/${o.id}`)} loading={orders.loading}
              empty="No hay documentos. Cree el primero con «Nuevo pedido»."
              toolbar={<SegmentedControl value={status} onChange={setStatus} size="xs" data={[{ value: 'all', label: 'Todos' }, { value: 'draft', label: 'Borrador' },
                { value: 'pending_approval', label: 'Por aprobar' }, { value: 'confirmed', label: 'Por facturar' }, { value: 'invoiced', label: 'Facturados' }]} />} />
          : <DataTable key="invoices" data={invoices.rows} server={invoices.server} columns={invoiceColumns} rowKey={(i) => i.id} onRowClick={(i) => navigate(`/ventas/comprobantes/${i.id}`)}
              loading={invoices.loading} empty="Todavía no se emitió ningún comprobante." />}
      </Card>
    </Stack>
  )
}
