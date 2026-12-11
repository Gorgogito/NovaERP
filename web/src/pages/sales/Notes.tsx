import { useState, type FormEvent } from 'react'
import { Button, Card, Group, Modal, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { CREDIT_REASONS, DEBIT_REASONS, DOC_NAME, EDOC_STATUS, SalesPerms, TOTAL_REASONS, type InvoiceDto, type NoteDto } from '../../api/types'
import { useSession } from '../../session'
import { useAction } from '../../ui/hooks'
import { date, money } from '../../ui/format'

type Kind = 'credit' | 'debit'

/** Notas de un comprobante: lista y emisión. El servidor valida saldos, series y motivos. */
export default function Notes({ invoice, onIssued, onVoid, onRevert, onReissue }: { invoice: InvoiceDto; onIssued: () => Promise<unknown>; onVoid: (noteId: string) => void; onRevert: (noteId: string) => void; onReissue: (noteId: string) => void }) {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const [kind, setKind] = useState<Kind | null>(null)
  const [reason, setReason] = useState('01')
  const [why, setWhy] = useState('')
  const [series, setSeries] = useState('')
  const [values, setValues] = useState<Record<number, number | string>>({})
  const [concept, setConcept] = useState('')
  const [amount, setAmount] = useState<number | string>('')

  const byQuantity = kind === 'credit' && reason === '07'
  const byAmount = kind === 'credit' && (reason === '05' || reason === '09')
  const total = kind === 'credit' && TOTAL_REASONS.includes(reason)
  const canIssue = can(SalesPerms.Invoice) && invoice.electronic?.status === 'accepted' && !invoice.electronic.voidedAt && !invoice.electronic.voidPending

  const open = (k: Kind) => { setKind(k); setReason('01'); setWhy(''); setValues({}); setConcept(''); setAmount('')
    setSeries(`${invoice.docTypeCode === '03' ? 'B' : 'F'}${k === 'credit' ? 'C' : 'D'}01`) }

  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const lines = kind === 'debit'
      ? [{ description: concept, amount: Number(amount), affectation: reason === '03' ? 'unaffected' : 'taxed' }]
      : total ? null
      : Object.entries(values).filter(([, v]) => v !== '').map(([n, v]) => ({ invoiceLineNo: Number(n), [byQuantity ? 'quantity' : 'amount']: Number(v) }))
    const note = await api.request<NoteDto>(`/api/sales/invoices/${invoice.id}/${kind}-notes`, { method: 'POST', body: { seriesCode: series, reasonCode: reason, reason: why, issueDate: null, lines } })
    setKind(null)
    notifications.show({ color: 'teal', message: `${DOC_NAME[note.docTypeCode]} ${note.number} emitida: ${EDOC_STATUS[note.electronic?.status ?? ''] ?? '—'}` })
    // Avisos contables de la nota (percepción cobrada, depósito de detracción, saldo a favor…): se muestran aparte para que se lean.
    if (note.warnings?.length) notifications.show({ color: 'yellow', title: 'Tenga en cuenta', autoClose: false, message: note.warnings.join(' ') })
    await onIssued()
  }) }

  if (!invoice.notes?.length && !canIssue) return null
  return (
    <Card>
      <Group justify="space-between" mb={invoice.notes?.length ? 'sm' : 0}>
        <Title order={4}>Notas de crédito y débito</Title>
        {canIssue && <Group gap="xs">
          <Button variant="light" onClick={() => open('credit')}>Nota de crédito</Button>
          <Button variant="default" onClick={() => open('debit')}>Nota de débito</Button>
        </Group>}
      </Group>
      {!!invoice.notes?.length && <Table.ScrollContainer minWidth={560}><Table>
        <Table.Thead><Table.Tr><Table.Th>Nota</Table.Th><Table.Th>Número</Table.Th><Table.Th>Fecha</Table.Th><Table.Th className="num">Total</Table.Th><Table.Th /></Table.Tr></Table.Thead>
        <Table.Tbody>{invoice.notes.map((n) => <Table.Tr key={n.id}>
          <Table.Td>{DOC_NAME[n.docTypeCode]}</Table.Td><Table.Td>{n.number}</Table.Td><Table.Td>{date(n.issueDate)}</Table.Td><Table.Td className="num">{money(n.total, invoice.currencyCode)}</Table.Td>
          <Table.Td>{n.isVoided
            ? <Text size="sm" c="dimmed">{n.replacedByNumber ? `Rechazada, reemplazada por ${n.replacedByNumber}` : n.electronicStatus === 'rejected' ? 'Rechazada y revertida' : 'Anulada'}</Text>
            : <Group gap="xs" justify="flex-end">
              {n.electronicStatus === 'rejected' && <Text size="sm" c="red">Rechazada</Text>}
              {can(SalesPerms.Void) && (n.electronicStatus === 'rejected'
                ? <>{can(SalesPerms.Invoice) && <Button size="compact-sm" variant="light" onClick={() => onReissue(n.id)}>Reemitir</Button>}<Button size="compact-sm" variant="default" onClick={() => onRevert(n.id)}>Revertir</Button></>
                : <Button size="compact-sm" variant="subtle" color="red" onClick={() => onVoid(n.id)}>Anular</Button>)}
            </Group>}</Table.Td>
        </Table.Tr>)}</Table.Tbody>
      </Table></Table.ScrollContainer>}

      <Modal opened={kind !== null} onClose={() => setKind(null)} size="lg" title={kind === 'debit' ? 'Nueva nota de débito' : 'Nueva nota de crédito'}>
        <form onSubmit={submit}>
          <Stack>
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <TextInput label="Serie" value={series} onChange={(e) => setSeries(e.currentTarget.value.toUpperCase())} maxLength={4} required />
              <Select label="Motivo" value={reason} allowDeselect={false} onChange={(v) => { if (v) { setReason(v); setValues({}) } }}
                data={Object.entries(kind === 'debit' ? DEBIT_REASONS : CREDIT_REASONS).map(([value, label]) => ({ value, label }))} />
            </SimpleGrid>
            <TextInput label="Sustento" value={why} onChange={(e) => setWhy(e.currentTarget.value)} maxLength={250} required />
            {total && <Text size="sm" c="dimmed">Se anula el comprobante completo y la mercadería vuelve al inventario.</Text>}
            {(byQuantity || byAmount) && <Table>
              <Table.Thead><Table.Tr><Table.Th>Línea</Table.Th><Table.Th className="num">Facturado</Table.Th><Table.Th>{byQuantity ? 'Cantidad a devolver' : 'Importe a rebajar (sin IGV)'}</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>{invoice.lines.map((l) => <Table.Tr key={l.lineNo}>
                <Table.Td>{l.itemCode} · {l.description}</Table.Td><Table.Td className="num">{byQuantity ? l.quantity : money(l.netAmount, invoice.currencyCode)}</Table.Td>
                <Table.Td><NumberInput aria-label={`Línea ${l.lineNo}`} value={values[l.lineNo] ?? ''} onChange={(v) => setValues({ ...values, [l.lineNo]: v })} min={0} decimalScale={byQuantity ? 4 : 2} hideControls /></Table.Td>
              </Table.Tr>)}</Table.Tbody>
            </Table>}
            {kind === 'debit' && <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <TextInput label="Concepto" value={concept} onChange={(e) => setConcept(e.currentTarget.value)} maxLength={250} required />
              <NumberInput label="Importe sin IGV" description={reason === '03' ? 'Las penalidades van sin IGV' : undefined} value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls required />
            </SimpleGrid>}
            <Group justify="flex-end">
              <Button variant="default" onClick={() => setKind(null)}>Cancelar</Button>
              <Button type="submit" loading={busy}>Emitir</Button>
            </Group>
          </Stack>
        </form>
      </Modal>
    </Card>
  )
}
