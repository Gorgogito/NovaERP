import { useState, type FormEvent } from 'react'
import { Alert, Anchor, Badge, Button, Card, Group, Loader, Modal, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { modals } from '@mantine/modals'
import { notifications } from '@mantine/notifications'
import { Link, useNavigate, useParams } from 'react-router'
import { BATCH_STATUS, DOC_NAME, SalesPerms, TreasuryPerms, type BatchInfo, type InvoiceDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import Collect from './Collect'
import { EdocBadge } from './labels'
import Notes from './Notes'

export default function InvoiceView() {
  const { id } = useParams()
  const invoice = useFetch<InvoiceDto>(`/api/sales/invoices/${id}`)
  if (invoice.err) return <Alert color="red">{invoice.err}</Alert>
  if (!invoice.data) return <Loader />
  return <View key={invoice.data.id} invoice={invoice.data} reload={invoice.reload} />
}

function View({ invoice, reload }: { invoice: InvoiceDto; reload: () => Promise<void> }) {
  const { can, api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const [voiding, setVoiding] = useState<{ what: 'invoices' | 'notes'; id: string } | null>(null)
  const [reason, setReason] = useState('')
  const [series, setSeries] = useState('')
  const [day, setDay] = useState<string | null>(null)
  // Cambia tras cada acción para que el cobro vuelva a consultar el saldo.
  const [version, setVersion] = useState(0)
  const refresh = async () => { await reload(); setVersion((v) => v + 1) }
  const e = invoice.electronic
  const money_ = (n: number) => money(n, invoice.currencyCode)

  const askVoid = (what: 'invoices' | 'notes', id: string) => { setVoiding({ what, id }); setReason('') }
  const confirmVoid = (ev: FormEvent) => { ev.preventDefault(); if (!voiding) return; void run(async () => {
    const batch = await api.request<BatchInfo>(`/api/sales/${voiding.what}/${voiding.id}/void`, { method: 'POST', body: { reason } })
    setVoiding(null)
    notifications.show({ color: batch.status === 'rejected' ? 'red' : 'blue', message: `Baja ${batch.code}: ${BATCH_STATUS[batch.status] ?? batch.status}${batch.lastError ? ` · ${batch.lastError}` : ''}`, autoClose: 10000 })
    await refresh()
  }) }
  // Un comprobante rechazado no vale ante SUNAT: se deshacen su asiento, su stock y su saldo.
  const revert = (what: 'invoices' | 'notes', id: string) => modals.openConfirmModal({
    title: 'Revertir los efectos', children: <Text size="sm">Se deshacen el asiento, la salida de inventario y el saldo del comprobante rechazado.</Text>,
    labels: { confirm: 'Revertir', cancel: 'Volver' }, confirmProps: { color: 'red' },
    onConfirm: () => void run(async () => { await api.request(`/api/sales/${what}/${id}/revert-rejected`, { method: 'POST' }); await refresh() }, 'Efectos revertidos.'),
  })
  // La operación sí ocurrió: se emite otro número y el comprobante nuevo hereda la salida de stock, el saldo y los cobros.
  const reissue = (ev: FormEvent) => { ev.preventDefault(); void run(async () => {
    const next = await api.request<InvoiceDto>(`/api/sales/invoices/${invoice.id}/reissue`, { method: 'POST', body: { seriesCode: series || null, issueDate: day } })
    navigate(`/ventas/comprobantes/${next.id}`)
  }, 'Comprobante reemitido.') }
  const reissueNote = (id: string) => void run(async () => { await api.request(`/api/sales/notes/${id}/reissue`, { method: 'POST', body: {} }); await refresh() }, 'Nota reemitida.')

  return (
    <Stack>
      <PageHeader title={`${DOC_NAME[invoice.docTypeCode]} ${invoice.number}`} back={{ to: '/ventas/comprobantes', label: 'Facturas y boletas' }}
        badges={<>
          {e && <EdocBadge status={e.status} voided={!!e.voidedAt} />}
          {invoice.isAdvance && <Badge variant="outline">Anticipo</Badge>}
          {invoice.reverted && <Badge color="gray" variant="light">Revertido</Badge>}
        </>}>
        {can(SalesPerms.Void) && e?.status === 'accepted' && !e.voidedAt && !e.voidPending && <Button variant="subtle" color="red" onClick={() => askVoid('invoices', invoice.id)}>Anular comprobante</Button>}
      </PageHeader>

      {e?.voidedAt && <Alert color="gray" title="Comprobante anulado">La venta, la cuenta por cobrar y la salida de inventario se revirtieron.</Alert>}
      {e?.voidPending && <Alert color="blue">Anulación en curso: revísela en <Anchor component={Link} to="/facturacion" size="sm">Facturación electrónica</Anchor>.</Alert>}
      {invoice.isAdvance && <Alert color="blue">Comprobante de anticipo: la factura final del pedido lo descuenta.</Alert>}
      {(invoice.advanceTotal ?? 0) > 0 && <Alert color="blue">Descuenta anticipos por {money_(invoice.advanceTotal!)}; los importes mostrados son el saldo.</Alert>}
      {invoice.perceptionAmount > 0 && <Alert color="blue">Percepción del IGV: {money_(invoice.perceptionAmount)} · total a cobrar {money_(invoice.total + invoice.perceptionAmount)}.</Alert>}
      {invoice.detractionCode && <Alert color="blue">Sujeta a detracción (código {invoice.detractionCode}): {money_(invoice.detractionAmount)} a depositar en la cuenta del Banco de la Nación.</Alert>}
      {invoice.replacesNumber && <Alert color="gray">Reemplaza a {invoice.replacesNumber}, rechazado · operación del {date(invoice.operationDate)}.</Alert>}

      {e?.status === 'rejected' && (invoice.replacedByNumber
        ? <Alert color="gray">Rechazado y reemplazado por {invoice.replacedByNumber}.</Alert>
        : invoice.reverted
        ? <Alert color="gray">Rechazado y revertido. El pedido {invoice.orderNumber} puede facturarse de nuevo (con otro número) o cancelarse.</Alert>
        : <Alert color="red" title="SUNAT/OSE rechazó el comprobante">
          <Text size="sm" mb="sm">No tiene validez. Corrija la causa y elija una salida.</Text>
          {can(SalesPerms.Void) && can(SalesPerms.Invoice) && <form onSubmit={reissue}>
            <Group align="flex-end">
              <TextInput label="Serie del reemplazo" placeholder={invoice.number.split('-')[0]} value={series} onChange={(ev) => setSeries(ev.currentTarget.value.toUpperCase())} maxLength={4} w={150} />
              <DateInput label="Fecha del reemplazo" clearable value={day} onChange={setDay} valueFormat="DD/MM/YYYY" />
              <Button type="submit" loading={busy}>Reemitir</Button>
            </Group>
            <Text size="xs" mt={4}>Si la venta se hizo: nuevo número, mismas cantidades e importes; no mueve stock. Sin fecha, se usa la original si está en plazo (3 días) y, si no, la de hoy.</Text>
          </form>}
          {can(SalesPerms.Void) && <Group mt="md">
            <Button variant="default" onClick={() => revert('invoices', invoice.id)}>Revertir sus efectos</Button>
            <Text size="xs" maw={420}>Si la venta no se hizo o la mercadería volvió: repone el stock y el pedido queda por facturar.</Text>
          </Group>}
        </Alert>)}

      <Card>
        <SimpleGrid cols={{ base: 1, sm: 4 }} mb="md">
          <div><Text size="xs" c="dimmed">Cliente</Text><Text fw={600}>{invoice.partnerName}</Text></div>
          <div><Text size="xs" c="dimmed">Emisión</Text><Text>{date(invoice.issueDate)}</Text></div>
          <div><Text size="xs" c="dimmed">Vencimiento</Text><Text>{date(invoice.dueDate)}</Text></div>
          <div><Text size="xs" c="dimmed">Pedido</Text><Text>{invoice.orderNumber}</Text></div>
        </SimpleGrid>
        <Table.ScrollContainer minWidth={480}>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th className="num">Cantidad</Table.Th><Table.Th className="num">Importe</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{invoice.lines.map((l) => <Table.Tr key={l.lineNo}><Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{l.quantity}</Table.Td><Table.Td className="num">{money_(l.netAmount)}</Table.Td></Table.Tr>)}</Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        <Stack gap={2} align="flex-end" mt="md">
          <Text size="sm">Gravado {money_(invoice.taxable)}</Text>
          {invoice.exempt > 0 && <Text size="sm">Exonerado {money_(invoice.exempt)}</Text>}
          {invoice.unaffected > 0 && <Text size="sm">Inafecto {money_(invoice.unaffected)}</Text>}
          <Text size="sm">IGV {money_(invoice.igv)}</Text>
          <Text size="xl" fw={700}>Total {money_(invoice.total)}</Text>
          {invoice.currencyCode && invoice.currencyCode !== 'PEN' && <Text size="xs" c="dimmed">Tipo de cambio {invoice.exchangeRate}</Text>}
        </Stack>
      </Card>

      <Card>
        <Title order={4} mb="xs">Comprobante electrónico</Title>
        {e ? <>
          <Text size="sm">{e.responseCode ? `${e.responseCode}: ${e.responseDescription ?? ''}` : e.lastError ?? 'Sin respuesta todavía.'}</Text>
          {e.environment === 'SIMULACION' && <Text size="xs" c="dimmed">Ambiente de simulación, no válido ante SUNAT.</Text>}
          {invoice.docTypeCode === '03' && e.status === 'pending' && <Text size="xs" c="dimmed">Las boletas se informan con el resumen diario, en «Facturación electrónica».</Text>}
        </> : <Text size="sm" c="dimmed">Sin comprobante electrónico.</Text>}
        <Text size="xs" c="dimmed" mt="sm">Costo de ventas {money(invoice.costOfSales)} · Asiento {invoice.journalNumber ?? '—'} · Movimiento {invoice.inventoryNumber ?? '—'}</Text>
      </Card>

      {can(TreasuryPerms.Collect) && !invoice.reverted && !e?.voidPending && e?.status !== 'rejected' &&
        <Collect key={version} docTypeCode={invoice.docTypeCode} number={invoice.number} />}

      <Notes invoice={invoice} onIssued={refresh} onVoid={(id) => askVoid('notes', id)} onRevert={(id) => revert('notes', id)} onReissue={reissueNote} />

      <Modal opened={voiding !== null} onClose={() => setVoiding(null)} title={voiding?.what === 'notes' ? 'Anular la nota' : 'Anular el comprobante'}>
        <form onSubmit={confirmVoid}>
          <Stack>
            <TextInput label="Motivo de la anulación" value={reason} onChange={(ev) => setReason(ev.currentTarget.value)} minLength={3} maxLength={100} required data-autofocus />
            <Text size="sm" c="dimmed">La baja solo procede si el documento no se entregó al cliente.</Text>
            <Group justify="flex-end">
              <Button variant="default" onClick={() => setVoiding(null)}>Cancelar</Button>
              <Button type="submit" color="red" loading={busy}>Confirmar anulación</Button>
            </Group>
          </Stack>
        </form>
      </Modal>
    </Stack>
  )
}
