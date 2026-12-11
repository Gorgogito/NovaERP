import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Group, Modal, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { PurPerms, type PurchaseInvoiceDto, type SupplierNoteDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { RecordBadge } from './labels'

const REASONS: Record<string, string> = { return: 'Devolución', discount: 'Rebaja (nota de crédito)', price_increase: 'Aumento de precio (nota de débito)' }

/** Notas de crédito y débito del proveedor sobre una factura registrada. */
export default function SupplierNotes({ invoice }: { invoice: PurchaseInvoiceDto }) {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const notes = useFetch<SupplierNoteDto[]>(`/api/purchasing/invoices/${invoice.id}/notes`)
  const [adding, setAdding] = useState(false)
  const [voiding, setVoiding] = useState<SupplierNoteDto | null>(null)
  const [reason, setReason] = useState('return')
  const [series, setSeries] = useState('')
  const [number, setNumber] = useState('')
  const [issued, setIssued] = useState<string | null>(todayPe())
  const [values, setValues] = useState<Record<number, number | string>>({})

  const open = () => { setReason('return'); setSeries(''); setNumber(''); setIssued(todayPe()); setValues({}); setAdding(true) }
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const lines = Object.entries(values).filter(([, v]) => v !== '').map(([n, v]) => ({ lineNo: Number(n), [reason === 'return' ? 'quantity' : 'amount']: Number(v) }))
    await api.request(`/api/purchasing/invoices/${invoice.id}/notes`, { method: 'POST', body: { reason, series, number, issueDate: issued, postingDate: null, description: null, igv: null, lines } })
    setAdding(false); await notes.reload()
  }, 'Nota registrada.') }

  const canAdd = can(PurPerms.Bill) && !invoice.isReversed
  return (
    <Card>
      <Group justify="space-between" mb="sm">
        <Title order={4}>Notas del proveedor</Title>
        {canAdd && <Button variant="light" onClick={open}>Nueva nota</Button>}
      </Group>
      {notes.err && <Alert color="red">{notes.err}</Alert>}
      {notes.data?.length === 0 && <Text size="sm" c="dimmed">Sin notas.</Text>}
      {!!notes.data?.length && <Table.ScrollContainer minWidth={520}><Table>
        <Table.Thead><Table.Tr><Table.Th>Número</Table.Th><Table.Th>Motivo</Table.Th><Table.Th>Emisión</Table.Th><Table.Th className="num">Total</Table.Th><Table.Th /></Table.Tr></Table.Thead>
        <Table.Tbody>{notes.data.map((n) => <Table.Tr key={n.id}>
          <Table.Td>{n.number}</Table.Td><Table.Td>{REASONS[n.reason] ?? n.reason}</Table.Td><Table.Td>{date(n.issueDate)}</Table.Td><Table.Td className="num">{money(n.total, invoice.currencyCode)}</Table.Td>
          <Table.Td ta="right">{n.isReversed ? <RecordBadge reversed feminine /> : can(PurPerms.Reverse) && <Button size="compact-sm" variant="subtle" color="red" onClick={() => setVoiding(n)}>Anular</Button>}</Table.Td>
        </Table.Tr>)}</Table.Tbody>
      </Table></Table.ScrollContainer>}

      <Modal opened={adding} onClose={() => setAdding(false)} size="lg" title="Nota del proveedor">
        <form onSubmit={submit}><Stack>
          <Select label="Motivo" value={reason} allowDeselect={false} onChange={(v) => { if (v) { setReason(v); setValues({}) } }} data={Object.entries(REASONS).map(([value, label]) => ({ value, label }))} />
          <SimpleGrid cols={{ base: 1, sm: 3 }}>
            <TextInput label="Serie" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required />
            <TextInput label="Número" inputMode="numeric" value={number} onChange={(e) => setNumber(e.currentTarget.value)} maxLength={8} required />
            <DateInput label="Emisión" value={issued} onChange={setIssued} maxDate={todayPe()} valueFormat="DD/MM/YYYY" required />
          </SimpleGrid>
          <Table.ScrollContainer minWidth={420}><Table>
            <Table.Thead><Table.Tr><Table.Th>Línea</Table.Th><Table.Th className="num">Facturado</Table.Th><Table.Th w={160}>{reason === 'return' ? 'Cantidad devuelta' : 'Importe sin IGV'}</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{invoice.lines.map((l) => <Table.Tr key={l.lineNo}>
              <Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{reason === 'return' ? l.quantity : money(l.netAmount, invoice.currencyCode)}</Table.Td>
              <Table.Td><NumberInput aria-label={`Línea ${l.lineNo}`} value={values[l.lineNo] ?? ''} onChange={(v) => setValues({ ...values, [l.lineNo]: v })} min={0} decimalScale={reason === 'return' ? 4 : 2} hideControls /></Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table></Table.ScrollContainer>
          <Group justify="flex-end"><Button variant="default" onClick={() => setAdding(false)}>Cancelar</Button><Button type="submit" loading={busy}>Registrar nota</Button></Group>
        </Stack></form>
      </Modal>
      {voiding && <ReasonModal title={`Anular la nota ${voiding.number}`} busy={busy} onClose={() => setVoiding(null)}
        onConfirm={(why) => run(async () => { await api.request(`/api/purchasing/notes/${voiding.id}/reverse`, { method: 'POST', body: { reason: why } }); await notes.reload() }, 'Nota anulada.')} />}
    </Card>
  )
}
