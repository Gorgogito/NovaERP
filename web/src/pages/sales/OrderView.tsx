import { useState, type FormEvent } from 'react'
import { Alert, Anchor, Badge, Button, Card, Group, Loader, NumberInput, Select, SimpleGrid, Stack, Stepper, Table, Text, TextInput, Title } from '@mantine/core'
import { modals } from '@mantine/modals'
import { Link, useNavigate, useParams } from 'react-router'
import { PERCEPTION_REGIMES, SalesPerms, type InvoiceDto, type OrderDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { DetractionFields, detractionExtra } from '../../ui/detraction'
import { AFFECTATION, ORDER_TYPE, OrderBadge } from './labels'

export default function OrderView() {
  const { id } = useParams()
  const order = useFetch<OrderDto>(`/api/sales/orders/${id}`)
  if (order.err) return <Alert color="red">{order.err}</Alert>
  if (!order.data) return <Loader />
  return <View key={order.data.id} order={order.data} reload={order.reload} />
}

function View({ order, reload }: { order: OrderDto; reload: () => Promise<void> }) {
  const { can, api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  // Factura para clientes con RUC; boleta para el resto. Se puede cambiar la serie.
  const [series, setSeries] = useState(order.partnerDocType === '6' ? 'F001' : 'B001')
  const [detraction, setDetraction] = useState('')
  const [extra, setExtra] = useState<Record<string, string>>({})
  const [perception, setPerception] = useState('')
  const [advance, setAdvance] = useState<{ amount: number | string; affectation: string }>({ amount: '', affectation: 'taxed' })
  const isOrder = order.docType === 'order'
  const isInvoice = series.startsWith('F')

  const post = (what: 'confirm' | 'cancel', success: string) => run(async () => { await api.request(`/api/sales/orders/${order.id}/${what}`, { method: 'POST' }); await reload() }, success)
  const convert = () => run(async () => {
    const created = await api.request<OrderDto>(`/api/sales/orders/${order.id}/convert`, { method: 'POST' })
    navigate(`/ventas/pedidos/${created.id}`)
  }, 'Cotización convertida en pedido.')
  const confirmCancel = () => modals.openConfirmModal({
    title: `Cancelar ${order.number}`, children: <Text size="sm">El documento quedará cancelado y no podrá volver a usarse.</Text>,
    labels: { confirm: 'Cancelar documento', cancel: 'Volver' }, confirmProps: { color: 'red' }, onConfirm: () => void post('cancel', 'Documento cancelado.'),
  })
  const issue = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const invoice = await api.request<InvoiceDto>(`/api/sales/orders/${order.id}/invoice`, { method: 'POST', body: {
      seriesCode: series, issueDate: null, dueDate: perception ? todayPe() : null, perceptionRegime: perception || null,
      detractionCode: isInvoice ? detraction || null : null, ...(isInvoice ? detractionExtra(detraction, extra) : {}) } })
    navigate(`/ventas/comprobantes/${invoice.id}`)
  }, 'Comprobante emitido.') }
  // El anticipo no mueve stock; la factura final del pedido lo descuenta.
  const issueAdvance = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/sales/orders/${order.id}/advance`, { method: 'POST', body: { seriesCode: series, amount: Number(advance.amount), affectation: advance.affectation } })
    setAdvance({ amount: '', affectation: 'taxed' }); await reload()
  }, 'Anticipo facturado.') }

  const step = order.status === 'invoiced' ? 3 : order.status === 'confirmed' ? 2 : 1
  const open = !['invoiced', 'cancelled', 'converted'].includes(order.status)

  return (
    <Stack>
      <PageHeader title={order.number} back={{ to: '/ventas', label: 'Ventas' }} badges={<><Badge variant="outline" color="gray">{ORDER_TYPE[order.docType]}</Badge><OrderBadge status={order.status} /></>}>
        {['draft', 'pending_approval'].includes(order.status) && can(SalesPerms.Manage) && <Button variant="default" component={Link} to={`/ventas/pedidos/${order.id}/editar`}>Editar</Button>}
        {!isOrder && order.status === 'draft' && can(SalesPerms.Manage) && <Button onClick={() => void convert()} loading={busy}>Convertir en pedido</Button>}
        {isOrder && ['draft', 'pending_approval'].includes(order.status) && can(SalesPerms.Confirm) && <Button onClick={() => void post('confirm', 'Pedido enviado a confirmación.')} loading={busy}>Confirmar pedido</Button>}
        {order.invoiceId && <Button component={Link} to={`/ventas/comprobantes/${order.invoiceId}`}>Ver comprobante</Button>}
        {open && can(SalesPerms.Manage) && <Button variant="subtle" color="red" onClick={confirmCancel}>Cancelar documento</Button>}
      </PageHeader>

      {isOrder && !['cancelled', 'converted'].includes(order.status) && <Card>
        <Stepper active={step} size="sm" allowNextStepsSelect={false}>
          <Stepper.Step label="Borrador" description="Pedido registrado" />
          <Stepper.Step label="Confirmado" description={order.status === 'pending_approval' ? 'Esperando aprobación' : 'Aprobado para facturar'} />
          <Stepper.Step label="Facturado" description="Comprobante emitido" />
        </Stepper>
      </Card>}
      {order.status === 'pending_approval' && <Alert color="yellow">Esperando aprobación. Cuando se apruebe, vuelva a pulsar «Confirmar pedido».</Alert>}

      <Card>
        <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
          <div><Text size="xs" c="dimmed">Cliente</Text><Text fw={600}>{order.partnerName}</Text></div>
          <div><Text size="xs" c="dimmed">Fecha</Text><Text>{date(order.issueDate)}</Text></div>
          {order.notes && <div><Text size="xs" c="dimmed">Notas</Text><Text size="sm">{order.notes}</Text></div>}
        </SimpleGrid>
        <Table.ScrollContainer minWidth={640}>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th className="num">Cantidad</Table.Th><Table.Th className="num">Precio</Table.Th><Table.Th className="num">Desc. %</Table.Th><Table.Th>Afectación</Table.Th><Table.Th className="num">Importe</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{order.lines.map((l) => <Table.Tr key={l.lineNo}>
              <Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{l.quantity}</Table.Td><Table.Td className="num">{money(l.unitPrice, order.currencyCode)}</Table.Td>
              <Table.Td className="num">{l.discountPct}</Table.Td><Table.Td>{AFFECTATION[l.affectation] ?? l.affectation}</Table.Td><Table.Td className="num">{money(l.netAmount, order.currencyCode)}</Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        <Stack gap={2} align="flex-end" mt="md">
          <Text size="sm">Gravado {money(order.taxable, order.currencyCode)}</Text>
          {order.exempt > 0 && <Text size="sm">Exonerado {money(order.exempt, order.currencyCode)}</Text>}
          {order.unaffected > 0 && <Text size="sm">Inafecto {money(order.unaffected, order.currencyCode)}</Text>}
          <Text size="sm">IGV {money(order.igv, order.currencyCode)}</Text>
          <Text size="xl" fw={700}>Total {money(order.total, order.currencyCode)}</Text>
        </Stack>
      </Card>

      {order.status === 'confirmed' && can(SalesPerms.Invoice) && <Card>
        <Title order={4} mb="sm">Emitir comprobante</Title>
        <form onSubmit={issue}>
          <Stack>
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <TextInput label="Serie" description="F para factura, B para boleta" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required />
              <Select label="Percepción del IGV" description="Solo en ventas al contado" placeholder="Sin percepción" clearable value={perception || null} onChange={(v) => setPerception(v ?? '')}
                data={Object.entries(PERCEPTION_REGIMES).map(([value, v]) => ({ value, label: v.name }))} />
            </SimpleGrid>
            {isInvoice && <DetractionFields code={detraction} onCode={setDetraction} values={extra} onValues={setExtra} />}
            <Group justify="flex-end"><Button type="submit" loading={busy}>Emitir {isInvoice ? 'factura' : 'boleta'}</Button></Group>
          </Stack>
        </form>
      </Card>}

      {((order.advances?.length ?? 0) > 0 || (isOrder && order.status === 'confirmed' && can(SalesPerms.Invoice))) && <Card>
        <Title order={4} mb="sm">Anticipos</Title>
        {(order.advances?.length ?? 0) > 0 && <Table mb="md">
          <Table.Thead><Table.Tr><Table.Th>Comprobante</Table.Th><Table.Th>Fecha</Table.Th><Table.Th className="num">Total</Table.Th><Table.Th>Estado</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{order.advances!.map((a) => <Table.Tr key={a.id}>
            <Table.Td><Anchor component={Link} to={`/ventas/comprobantes/${a.id}`} size="sm">{a.number}</Anchor></Table.Td><Table.Td>{date(a.issueDate)}</Table.Td>
            <Table.Td className="num">{money(a.total, order.currencyCode)}</Table.Td>
            <Table.Td><Badge variant="light" color={a.reverted ? 'gray' : a.applied ? 'teal' : 'blue'}>{a.reverted ? 'Sin efecto' : a.applied ? 'Descontado' : 'Por descontar'}</Badge></Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table>}
        {isOrder && order.status === 'confirmed' && can(SalesPerms.Invoice) && <form onSubmit={issueAdvance}>
          <Group align="flex-end">
            <NumberInput label="Importe del anticipo (con IGV)" value={advance.amount} onChange={(v) => setAdvance({ ...advance, amount: v })} min={0} decimalScale={2} thousandSeparator="," hideControls required />
            <Select label="Afectación" value={advance.affectation} allowDeselect={false} onChange={(v) => v && setAdvance({ ...advance, affectation: v })} data={Object.entries(AFFECTATION).map(([value, label]) => ({ value, label }))} />
            <Button type="submit" variant="light" loading={busy}>Facturar anticipo</Button>
          </Group>
          <Text size="xs" c="dimmed" mt="xs">Se emite con la serie {series}; la factura final del pedido lo descuenta.</Text>
        </form>}
      </Card>}
    </Stack>
  )
}
