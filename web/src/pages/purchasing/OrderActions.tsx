import { useState, type FormEvent } from 'react'
import { Button, Group, Modal, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import type { PartnerSummary, PurchaseOrderDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import { DETRACTION_OPTIONS } from '../../ui/detraction'
import { useAction } from '../../ui/hooks'
import RecordSelect from '../../ui/RecordSelect'
import { partnerLabel, useRecords } from '../../ui/records'
import { toBill, toReceive, type OrderLine } from './pending'
import { SUPPLIER_DOC } from './labels'

interface Props { order: PurchaseOrderDto; onDone: () => Promise<unknown>; onClose: () => void }

function Footer({ busy, onClose, label }: { busy: boolean; onClose: () => void; label: string }) {
  return <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>{label}</Button></Group>
}

/** Cantidades a procesar: sin cambios se envía null y el servidor toma todo lo pendiente. */
function usePending(order: PurchaseOrderDto, pending: (l: OrderLine) => number) {
  const [qty, setQty] = useState<Record<number, number | string>>({})
  const rows = order.lines.filter((l) => pending(l) > 0)
  const chosen = Object.keys(qty).length === 0 ? null
    : rows.map((l) => ({ lineNo: l.lineNo, quantity: Number(qty[l.lineNo] ?? pending(l)) })).filter((l) => l.quantity !== 0)
  const table = <Table.ScrollContainer minWidth={420}><Table>
    <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th className="num">Pendiente</Table.Th><Table.Th w={140}>Cantidad</Table.Th></Table.Tr></Table.Thead>
    <Table.Tbody>{rows.map((l) => <Table.Tr key={l.lineNo}>
      <Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{pending(l)}</Table.Td>
      <Table.Td><NumberInput aria-label={`Cantidad, línea ${l.lineNo}`} value={qty[l.lineNo] ?? pending(l)} onChange={(v) => setQty({ ...qty, [l.lineNo]: v })} min={0} max={pending(l)} decimalScale={4} hideControls /></Table.Td>
    </Table.Tr>)}</Table.Tbody>
  </Table></Table.ScrollContainer>
  return { chosen, table }
}

export function ReceiveModal({ order, onDone, onClose }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [reference, setReference] = useState('')
  const { chosen, table } = usePending(order, toReceive)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/purchasing/orders/${order.id}/receipts`, { method: 'POST', body: { date: null, reference: reference.trim() || null, lines: chosen } })
    onClose(); await onDone()
  }, 'Recepción registrada.') }
  return (
    <Modal opened onClose={onClose} size="lg" title="Recepción de mercadería">
      <form onSubmit={submit}><Stack>
        <TextInput label="Guía de remisión" description="Opcional" value={reference} onChange={(e) => setReference(e.currentTarget.value)} maxLength={50} />
        {table}
        <Footer busy={busy} onClose={onClose} label="Registrar recepción" />
      </Stack></form>
    </Modal>
  )
}

export function BillModal({ order, onDone, onClose }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [type, setType] = useState('01')
  const [series, setSeries] = useState('')
  const [number, setNumber] = useState('')
  const [issued, setIssued] = useState<string | null>(todayPe())
  const [due, setDue] = useState<string | null>(null)
  const [igv, setIgv] = useState<number | string>('')
  const [detraction, setDetraction] = useState('')
  const [reference, setReference] = useState<number | string>('')
  const { chosen, table } = usePending(order, toBill)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/purchasing/orders/${order.id}/invoices`, { method: 'POST', body: {
      docTypeCode: type, series, number, issueDate: issued, dueDate: due, postingDate: null, igv: igv === '' ? null : Number(igv),
      detractionCode: detraction || null, referenceValue: detraction === '027' && reference !== '' ? Number(reference) : null, lines: chosen } })
    onClose(); await onDone()
  }, 'Factura registrada.') }
  return (
    <Modal opened onClose={onClose} size="lg" title="Factura del proveedor">
      <form onSubmit={submit}><Stack>
        <SimpleGrid cols={{ base: 1, sm: 3 }}>
          <Select label="Tipo" value={type} allowDeselect={false} onChange={(v) => v && setType(v)} data={Object.entries(SUPPLIER_DOC).map(([value, label]) => ({ value, label }))} />
          <TextInput label="Serie" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required />
          <TextInput label="Número" inputMode="numeric" value={number} onChange={(e) => setNumber(e.currentTarget.value)} maxLength={8} required />
          <DateInput label="Emisión" value={issued} onChange={setIssued} valueFormat="DD/MM/YYYY" required />
          <DateInput label="Vencimiento" placeholder="Según el proveedor" clearable value={due} onChange={setDue} minDate={issued ?? undefined} valueFormat="DD/MM/YYYY" />
          <NumberInput label="IGV del comprobante" placeholder="Calculado" value={igv} onChange={setIgv} min={0} decimalScale={2} hideControls />
        </SimpleGrid>
        <Select label="Detracción" placeholder="Sin detracción" clearable searchable value={detraction || null} onChange={(v) => setDetraction(v ?? '')} data={DETRACTION_OPTIONS} />
        {detraction === '027' && <NumberInput label="Valor referencial del servicio" value={reference} onChange={setReference} min={0} decimalScale={2} hideControls />}
        {table}
        <Footer busy={busy} onClose={onClose} label="Registrar factura" />
      </Stack></form>
    </Modal>
  )
}

/** El anticipo se registra con su comprobante; las facturas siguientes lo descuentan. */
export function AdvanceModal({ order, onDone, onClose }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [series, setSeries] = useState('')
  const [number, setNumber] = useState('')
  const [issued, setIssued] = useState<string | null>(todayPe())
  const [amount, setAmount] = useState<number | string>('')
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/purchasing/orders/${order.id}/advances`, { method: 'POST', body: { series, number, issueDate: issued, amount: Number(amount) } })
    onClose(); await onDone()
  }, 'Anticipo registrado.') }
  return (
    <Modal opened onClose={onClose} title="Anticipo al proveedor">
      <form onSubmit={submit}><Stack>
        <SimpleGrid cols={2}>
          <TextInput label="Serie" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required data-autofocus />
          <TextInput label="Número" inputMode="numeric" value={number} onChange={(e) => setNumber(e.currentTarget.value)} maxLength={8} required />
        </SimpleGrid>
        <DateInput label="Emisión" value={issued} onChange={setIssued} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
        <NumberInput label={`Total del anticipo con IGV (${order.currencyCode ?? 'PEN'})`} value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls required />
        <Footer busy={busy} onClose={onClose} label="Registrar anticipo" />
      </Stack></form>
    </Modal>
  )
}

const DAM = { customsCode: '118', damNumber: '', invoiceNumber: '' }

/** Nacionalización con DAM de toda la mercadería pendiente de una orden en moneda extranjera. */
export function ImportModal({ order, onDone, onClose }: Props) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [head, setHead] = useState(DAM)
  const [invoiceDate, setInvoiceDate] = useState<string | null>(null)
  const [payee, setPayee] = useState<string | null>(null)
  const [paidTo, setPaidTo] = useState<string>('agent')
  const [igvPaid, setIgvPaid] = useState<string | null>(null)
  const suppliers = useRecords<PartnerSummary>('/api/masterdata/partners', [payee])
  const [amounts, setAmounts] = useState<Record<string, number | string>>({})
  const amount = (k: string, label: string) => <NumberInput label={label} value={amounts[k] ?? ''} onChange={(v) => setAmounts({ ...amounts, [k]: v })} min={0} decimalScale={2} thousandSeparator="," hideControls />
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/purchasing/orders/${order.id}/imports`, { method: 'POST', body: {
      ...head, date: todayPe(), invoiceDate, customsPartnerId: payee, lines: null,
      freightInsurance: Number(amounts.freightInsurance) || 0, insurance: Number(amounts.insurance) || 0, igvPaidDate: igvPaid, customsPaidTo: paidTo, duties: Number(amounts.duties) || 0, igv: Number(amounts.igv) || 0, perception: Number(amounts.perception) || 0 } })
    onClose(); await onDone()
  }, 'Importación registrada.') }
  return (
    <Modal opened onClose={onClose} size="lg" title="Importación (DAM)">
      <form onSubmit={submit}><Stack>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <TextInput label="Aduana" value={head.customsCode} onChange={(e) => setHead({ ...head, customsCode: e.currentTarget.value })} maxLength={3} required />
          <TextInput label="Número de DAM" value={head.damNumber} onChange={(e) => setHead({ ...head, damNumber: e.currentTarget.value })} maxLength={6} required />
          <TextInput label="Factura del exterior" value={head.invoiceNumber} onChange={(e) => setHead({ ...head, invoiceNumber: e.currentTarget.value })} maxLength={20} required />
          <DateInput label="Fecha de la factura" value={invoiceDate} onChange={setInvoiceDate} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
          {amount('freightInsurance', `Flete y seguro (${order.currencyCode})`)}
          {amount('insurance', `De ese total, seguro (${order.currencyCode})`)}
          {amount('duties', 'Aranceles (soles)')}
          {amount('igv', 'IGV de aduana (soles)')}
          {amount('perception', 'Percepción (soles)')}
          <DateInput label="Fecha de pago del IGV" description="Desde ella nace el crédito fiscal; vacío = fecha de la DAM" value={igvPaid} onChange={setIgvPaid} maxDate={todayPe()} valueFormat="DD/MM/YYYY" clearable />
          <Select label="Los tributos se pagan a" value={paidTo} onChange={(v) => v && setPaidTo(v)} allowDeselect={false}
            data={[{ value: 'agent', label: 'Agente de aduana (adelanta y factura)' }, { value: 'sunat', label: 'SUNAT (directo)' }]} />
        </SimpleGrid>
        <RecordSelect label="Tributos a pagar a" required path="/api/masterdata/partners?role=supplier&active=true" records={suppliers} format={partnerLabel} value={payee} onChange={setPayee} />
        <Text size="sm" c="dimmed">Ingresa toda la mercadería pendiente al costo en soles (FOB, flete, seguro y aranceles) al tipo de cambio venta del día.</Text>
        <Footer busy={busy} onClose={onClose} label="Registrar importación" />
      </Stack></form>
    </Modal>
  )
}
