import { useState } from 'react'
import { Alert, Anchor, Button, Card, Loader, SimpleGrid, Stack, Table, Text } from '@mantine/core'
import { Link, useParams } from 'react-router'
import { PurPerms, TreasuryPerms, type OpenItemDto, type PurchaseInvoiceDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { RecordBadge, SUPPLIER_DOC } from './labels'
import SupplierNotes from './SupplierNotes'

export default function InvoiceView() {
  const { id } = useParams()
  const invoice = useFetch<PurchaseInvoiceDto>(`/api/purchasing/invoices/${id}`)
  if (invoice.err) return <Alert color="red">{invoice.err}</Alert>
  if (!invoice.data) return <Loader />
  return <View key={invoice.data.id} invoice={invoice.data} reload={invoice.reload} />
}

function View({ invoice, reload }: { invoice: PurchaseInvoiceDto; reload: () => Promise<void> }) {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [voiding, setVoiding] = useState(false)
  const m = (n: number) => money(n, invoice.currencyCode)
  // El saldo vive en tesorería: se busca el documento pendiente que generó esta factura.
  const payables = useFetch<OpenItemDto[]>(can(TreasuryPerms.Read) && !invoice.isReversed ? '/api/treasury/open-items?kind=payable' : null)
  const pending = payables.data?.find((i) => i.sourceId === invoice.id)

  return (
    <Stack>
      <PageHeader title={`${SUPPLIER_DOC[invoice.docTypeCode] ?? 'Comprobante'} ${invoice.number}`} back={{ to: '/compras/facturas', label: 'Facturas de proveedores' }} badges={<RecordBadge reversed={invoice.isReversed} feminine={invoice.docTypeCode === '01'} />}>
        {pending && pending.balance > 0 && !pending.onHold && can(TreasuryPerms.Pay) && <Button component={Link} to={`/pagos/nuevo?origen=${invoice.id}`}>Registrar pago</Button>}
        {!invoice.isReversed && can(PurPerms.Reverse) && <Button variant="subtle" color="red" onClick={() => setVoiding(true)}>Anular factura</Button>}
      </PageHeader>
      {pending && <Alert color="gray">Saldo por pagar: <b>{money(pending.balance, pending.currencyCode)}</b>{pending.detractionPending > 0 && ` · detracción por depositar ${money(pending.detractionPending)}`}</Alert>}
      {invoice.isAdvance && <Alert color="blue">Anticipo: las facturas siguientes de la orden lo descuentan.</Alert>}
      {(invoice.advanceTotal ?? 0) > 0 && <Alert color="blue">Descuenta anticipos por {m(invoice.advanceTotal!)}; los importes mostrados son el saldo.</Alert>}

      <Card>
        <SimpleGrid cols={{ base: 1, sm: 4 }} mb="md">
          <div><Text size="xs" c="dimmed">Proveedor</Text><Text fw={600}>{invoice.partnerName}</Text>{invoice.partnerDocNumber && <Text size="xs">{invoice.partnerDocNumber}</Text>}</div>
          <div><Text size="xs" c="dimmed">Emisión</Text><Text>{date(invoice.issueDate)}</Text></div>
          <div><Text size="xs" c="dimmed">Vencimiento</Text><Text>{date(invoice.dueDate)}</Text></div>
          <div><Text size="xs" c="dimmed">Orden de compra</Text><Anchor component={Link} to={`/compras/ordenes/${invoice.orderId}`}>{invoice.orderNumber}</Anchor></div>
        </SimpleGrid>
        <Table.ScrollContainer minWidth={480}>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th className="num">Cantidad</Table.Th><Table.Th className="num">Importe</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{invoice.lines.map((l) => <Table.Tr key={l.lineNo}><Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{l.quantity}</Table.Td><Table.Td className="num">{m(l.netAmount)}</Table.Td></Table.Tr>)}</Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        <Stack gap={2} align="flex-end" mt="md">
          <Text size="sm">Gravado {m(invoice.taxable)}</Text>
          {invoice.exempt > 0 && <Text size="sm">Exonerado {m(invoice.exempt)}</Text>}
          {invoice.unaffected > 0 && <Text size="sm">Inafecto {m(invoice.unaffected)}</Text>}
          <Text size="sm">IGV {m(invoice.igv)}</Text>
          <Text size="xl" fw={700}>Total {m(invoice.total)}</Text>
          {invoice.currencyCode && invoice.currencyCode !== 'PEN' && <Text size="xs" c="dimmed">Tipo de cambio {invoice.exchangeRate}</Text>}
        </Stack>
        <Text size="xs" c="dimmed" mt="sm">Registro {date(invoice.postingDate)} · Asiento {invoice.journalNumber}</Text>
      </Card>

      {!invoice.isAdvance && <SupplierNotes invoice={invoice} />}
      {voiding && <ReasonModal title={`Anular ${invoice.number}`} busy={busy} onClose={() => setVoiding(false)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/purchasing/invoices/${invoice.id}/reverse`, { method: 'POST', body: { reason } }); await reload() }, 'Factura anulada.')} />}
    </Stack>
  )
}
