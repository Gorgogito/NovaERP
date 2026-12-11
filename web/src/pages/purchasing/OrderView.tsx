import { useState } from 'react'
import { Alert, Anchor, Badge, Button, Card, Group, Loader, SimpleGrid, Stack, Stepper, Table, Text, Title } from '@mantine/core'
import { modals } from '@mantine/modals'
import { Link, useParams } from 'react-router'
import { PurPerms, type PurchaseOrderDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { AdvanceModal, BillModal, ImportModal, ReceiveModal } from './OrderActions'
import { PurchaseBadge, RecordBadge } from './labels'
import { toBill, toReceive } from './pending'

type Action = 'receive' | 'bill' | 'advance' | 'import'
interface Reversal { what: 'receipts' | 'invoices' | 'imports'; id: string; label: string }

export default function OrderView() {
  const { id } = useParams()
  const order = useFetch<PurchaseOrderDto>(`/api/purchasing/orders/${id}`)
  if (order.err) return <Alert color="red">{order.err}</Alert>
  if (!order.data) return <Loader />
  return <View key={order.data.id} order={order.data} reload={order.reload} />
}

function View({ order, reload }: { order: PurchaseOrderDto; reload: () => Promise<void> }) {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [action, setAction] = useState<Action | null>(null)
  const [reversal, setReversal] = useState<Reversal | null>(null)
  const m = (n: number) => money(n, order.currencyCode)

  const open = ['draft', 'pending_approval'].includes(order.status)
  const confirmed = order.status === 'confirmed'
  const hasStockPending = order.lines.some((l) => toReceive(l) > 0)
  const hasBillable = order.lines.some((l) => toBill(l) > 0)
  const untouched = order.lines.every((l) => l.receivedQuantity === 0 && l.billedQuantity === 0)
  const abroad = (order.currencyCode ?? 'PEN') !== 'PEN'
  const hasAdvances = order.invoices.some((i) => i.isAdvance && !i.isReversed)

  const post = (what: 'confirm' | 'cancel' | 'close', success: string) => run(async () => { await api.request(`/api/purchasing/orders/${order.id}/${what}`, { method: 'POST' }); await reload() }, success)
  const ask = (what: 'cancel' | 'close') => modals.openConfirmModal({
    title: what === 'cancel' ? `Cancelar ${order.number}` : `Cerrar ${order.number}`,
    children: <Text size="sm">{what === 'cancel' ? 'La orden quedará cancelada y no podrá volver a usarse.' : 'Lo que falta recibir se da por no atendido.'}</Text>,
    labels: { confirm: what === 'cancel' ? 'Cancelar orden' : 'Cerrar orden', cancel: 'Volver' }, confirmProps: { color: 'red' },
    onConfirm: () => void post(what, what === 'cancel' ? 'Orden cancelada.' : 'Orden cerrada.'),
  })
  const reverse = (r: Reversal) => can(PurPerms.Reverse) && <Button size="compact-sm" variant="subtle" color="red" onClick={() => setReversal(r)}>{r.what === 'receipts' ? 'Revertir' : 'Anular'}</Button>

  // Una orden de solo servicios no pasa por almacén.
  const stock = order.lines.filter((l) => l.kind === 'inventory')
  const steps = [
    { label: 'Borrador', description: 'Orden registrada', done: true },
    { label: 'Confirmada', description: order.status === 'pending_approval' ? 'Esperando aprobación' : 'Aprobada', done: confirmed || order.status === 'closed' },
    ...(stock.length > 0 ? [{ label: 'Recibida', description: 'En almacén', done: stock.every((l) => l.receivedQuantity >= l.quantity) }] : []),
    { label: 'Facturada', description: 'Deuda registrada', done: order.lines.every((l) => l.billedQuantity >= l.quantity) },
  ]
  const pendingStep = steps.findIndex((s) => !s.done)
  const props = { order, onDone: reload, onClose: () => setAction(null) }

  return (
    <Stack>
      <PageHeader title={order.number} back={{ to: '/compras', label: 'Compras' }} badges={<PurchaseBadge status={order.status} />}>
        {open && can(PurPerms.Manage) && <Button variant="default" component={Link} to={`/compras/ordenes/${order.id}/editar`}>Editar</Button>}
        {open && can(PurPerms.Confirm) && <Button onClick={() => void post('confirm', 'Orden enviada a confirmación.')} loading={busy}>Confirmar orden</Button>}
        {confirmed && hasStockPending && can(PurPerms.Receive) && <Button onClick={() => setAction('receive')}>Recibir mercadería</Button>}
        {confirmed && hasBillable && can(PurPerms.Bill) && <Button onClick={() => setAction('bill')}>Registrar factura</Button>}
        {confirmed && can(PurPerms.Bill) && <Button variant="default" onClick={() => setAction('advance')}>Registrar anticipo</Button>}
        {confirmed && abroad && hasStockPending && can(PurPerms.Bill) && <Button variant="default" onClick={() => setAction('import')}>Importación (DAM)</Button>}
        {!['closed', 'cancelled'].includes(order.status) && untouched && !hasAdvances && can(PurPerms.Manage) && <Button variant="subtle" color="red" onClick={() => ask('cancel')}>Cancelar orden</Button>}
        {confirmed && !untouched && can(PurPerms.Manage) && <Button variant="subtle" color="red" onClick={() => ask('close')}>Cerrar orden</Button>}
      </PageHeader>

      {order.status !== 'cancelled' && <Card>
        <Stepper active={pendingStep < 0 ? steps.length : pendingStep} size="sm" allowNextStepsSelect={false}>
          {steps.map((s) => <Stepper.Step key={s.label} label={s.label} description={s.description} />)}
        </Stepper>
      </Card>}
      {order.status === 'pending_approval' && <Alert color="yellow">Esperando aprobación. Cuando se apruebe, vuelva a pulsar «Confirmar orden».</Alert>}

      <Card>
        <SimpleGrid cols={{ base: 1, sm: 4 }} mb="md">
          <div><Text size="xs" c="dimmed">Proveedor</Text><Text fw={600}>{order.partnerName}</Text></div>
          <div><Text size="xs" c="dimmed">Fecha</Text><Text>{date(order.issueDate)}</Text></div>
          <div><Text size="xs" c="dimmed">Entrega esperada</Text><Text>{date(order.expectedDate)}</Text></div>
          {order.notes && <div><Text size="xs" c="dimmed">Notas</Text><Text size="sm">{order.notes}</Text></div>}
        </SimpleGrid>
        <Table.ScrollContainer minWidth={680}>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th className="num">Cantidad</Table.Th><Table.Th className="num">Recibido</Table.Th><Table.Th className="num">Facturado</Table.Th><Table.Th className="num">Precio</Table.Th><Table.Th className="num">Importe</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{order.lines.map((l) => <Table.Tr key={l.lineNo}>
              <Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{l.quantity}</Table.Td><Table.Td className="num">{l.kind === 'inventory' ? l.receivedQuantity : '—'}</Table.Td>
              <Table.Td className="num">{l.billedQuantity}</Table.Td><Table.Td className="num">{m(l.unitPrice)}</Table.Td><Table.Td className="num">{m(l.netAmount)}</Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        <Stack gap={2} align="flex-end" mt="md">
          <Text size="sm">Gravado {m(order.taxable)}</Text>
          {order.exempt > 0 && <Text size="sm">Exonerado {m(order.exempt)}</Text>}
          {order.unaffected > 0 && <Text size="sm">Inafecto {m(order.unaffected)}</Text>}
          <Text size="sm">IGV {m(order.igv)}</Text>
          <Text size="xl" fw={700}>Total {m(order.total)}</Text>
        </Stack>
      </Card>

      {order.receipts.length > 0 && <Card>
        <Title order={4} mb="sm">Recepciones</Title>
        <Table.ScrollContainer minWidth={560}><Table>
          <Table.Thead><Table.Tr><Table.Th>Número</Table.Th><Table.Th>Fecha</Table.Th><Table.Th>Guía</Table.Th><Table.Th className="num">Importe (S/)</Table.Th><Table.Th>Asiento</Table.Th><Table.Th /></Table.Tr></Table.Thead>
          <Table.Tbody>{order.receipts.map((r) => <Table.Tr key={r.id}>
            <Table.Td>{r.number}</Table.Td><Table.Td>{date(r.date)}</Table.Td><Table.Td>{r.reference ?? '—'}</Table.Td><Table.Td className="num">{money(r.amount)}</Table.Td><Table.Td>{r.journalNumber}</Table.Td>
            <Table.Td ta="right">{r.isReversed ? <Badge color="gray" variant="light">Revertida</Badge> : reverse({ what: 'receipts', id: r.id, label: r.number })}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>
      </Card>}

      {order.invoices.length > 0 && <Card>
        <Title order={4} mb="sm">Facturas del proveedor</Title>
        <Table.ScrollContainer minWidth={560}><Table>
          <Table.Thead><Table.Tr><Table.Th>Número</Table.Th><Table.Th>Emisión</Table.Th><Table.Th>Vence</Table.Th><Table.Th className="num">Total</Table.Th><Table.Th /></Table.Tr></Table.Thead>
          <Table.Tbody>{order.invoices.map((i) => <Table.Tr key={i.id}>
            <Table.Td><Group gap="xs"><Anchor component={Link} to={`/compras/facturas/${i.id}`} size="sm">{i.number}</Anchor>{i.isAdvance && <Badge variant="outline" size="sm">Anticipo {i.applied ? 'descontado' : 'por descontar'}</Badge>}</Group></Table.Td>
            <Table.Td>{date(i.issueDate)}</Table.Td><Table.Td>{date(i.dueDate)}</Table.Td><Table.Td className="num">{m(i.total)}</Table.Td>
            <Table.Td ta="right">{i.isReversed ? <RecordBadge reversed feminine /> : reverse({ what: 'invoices', id: i.id, label: i.number })}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>
      </Card>}

      {(order.imports?.length ?? 0) > 0 && <Card>
        <Title order={4} mb="sm">Importaciones</Title>
        <Table.ScrollContainer minWidth={520}><Table>
          <Table.Thead><Table.Tr><Table.Th>DAM</Table.Th><Table.Th>Fecha</Table.Th><Table.Th className="num">Costo en almacén (S/)</Table.Th><Table.Th className="num">Tributos (S/)</Table.Th><Table.Th /></Table.Tr></Table.Thead>
          <Table.Tbody>{order.imports!.map((i) => <Table.Tr key={i.id}>
            <Table.Td>{i.number}{i.warning && !i.isReversed && <Text size="xs" c="orange.8">{i.warning}</Text>}</Table.Td><Table.Td>{date(i.date)}</Table.Td><Table.Td className="num">{money(i.landedCost)}</Table.Td><Table.Td className="num">{money(i.taxesPayable)}</Table.Td>
            <Table.Td ta="right">{i.isReversed ? <RecordBadge reversed feminine /> : reverse({ what: 'imports', id: i.id, label: i.number })}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>
      </Card>}

      {action === 'receive' && <ReceiveModal {...props} />}
      {action === 'bill' && <BillModal {...props} />}
      {action === 'advance' && <AdvanceModal {...props} />}
      {action === 'import' && <ImportModal {...props} />}
      {reversal && <ReasonModal title={`${reversal.what === 'receipts' ? 'Revertir' : 'Anular'} ${reversal.label}`} busy={busy} onClose={() => setReversal(null)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/purchasing/${reversal.what}/${reversal.id}/reverse`, { method: 'POST', body: { reason } }); await reload() }, 'Registro anulado.')} />}
    </Stack>
  )
}
