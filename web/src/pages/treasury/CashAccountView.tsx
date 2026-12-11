import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, FileInput, Group, Loader, Select, SimpleGrid, Stack, Table, Tabs, Text, Textarea } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { IconUpload } from '@tabler/icons-react'
import { useParams } from 'react-router'
import { TreasuryPerms, type AccountMovements, type CashAccountDto, type PaymentSummary, type StatementView } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { TaxPaymentModal, TransferModal } from './AccountActions'
import { date, money } from '../../ui/format'

const NONE: never[] = []

export default function CashAccountView() {
  const { id } = useParams()
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  if (accounts.err) return <Alert color="red">{accounts.err}</Alert>
  if (!accounts.data) return <Loader />
  const account = accounts.data.find((a) => a.id === id)
  if (!account) return <Alert color="yellow">La cuenta no existe.</Alert>
  return (
    <Stack>
      <PageHeader title={account.name} back={{ to: '/caja', label: 'Caja y bancos' }} badges={<Badge variant="outline" color="gray">{account.code} · {account.currencyCode}</Badge>} />
      <Tabs key={account.id} defaultValue="movements" keepMounted={false}>
        <Tabs.List mb="md"><Tabs.Tab value="movements">Movimientos</Tabs.Tab><Tabs.Tab value="statement">Extracto del banco</Tabs.Tab></Tabs.List>
        <Tabs.Panel value="movements"><Movements account={account} /></Tabs.Panel>
        <Tabs.Panel value="statement"><Statement account={account} /></Tabs.Panel>
      </Tabs>
    </Stack>
  )
}

function Movements({ account }: { account: CashAccountDto }) {
  const { can } = useSession()
  const [action, setAction] = useState<'tax' | 'transfer' | null>(null)
  const movements = useFetch<AccountMovements>(`/api/treasury/accounts/${account.id}/movements`)
  const m = (n: number) => money(n, account.currencyCode)
  const columns: Column<PaymentSummary>[] = [
    { key: 'date', header: 'Fecha', value: (p) => p.date, render: (p) => date(p.date) },
    { key: 'number', header: 'Número', value: (p) => p.number },
    { key: 'partner', header: 'Tercero', value: (p) => p.partnerName },
    { key: 'in', header: 'Entra', numeric: true, value: (p) => (p.flow === 'in' ? p.amount : 0), render: (p) => (p.flow === 'in' ? m(p.amount) : '') },
    { key: 'out', header: 'Sale', numeric: true, value: (p) => (p.flow === 'out' ? p.amount : 0), render: (p) => (p.flow === 'out' ? m(p.amount) : '') },
    { key: 'reconciled', header: 'Conciliado', value: (p) => p.reconciledOn ?? '', render: (p) => date(p.reconciledOn) },
  ]
  return (
    <Stack>
      {movements.err && <Alert color="red">{movements.err}</Alert>}
      {can(TreasuryPerms.Pay) && account.currencyCode === 'PEN' && <Group>
        <Button variant="default" onClick={() => setAction('tax')}>Pagar un tributo</Button>
        <Button variant="default" onClick={() => setAction('transfer')}>Traspasar a otra cuenta</Button>
      </Group>}
      {action === 'tax' && <TaxPaymentModal account={account} onClose={() => setAction(null)} onDone={movements.reload} />}
      {action === 'transfer' && <TransferModal account={account} onClose={() => setAction(null)} onDone={movements.reload} />}
      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <Card><Text size="sm" c="dimmed">Saldo inicial</Text><Text size="xl" fw={700}>{movements.data ? m(movements.data.opening) : '—'}</Text></Card>
        <Card><Text size="sm" c="dimmed">Saldo final</Text><Text size="xl" fw={700}>{movements.data ? m(movements.data.closing) : '—'}</Text></Card>
      </SimpleGrid>
      <Card>
        <DataTable data={movements.data?.rows ?? NONE} columns={columns} rowKey={(p) => p.id} loading={movements.loading} empty="Sin movimientos." />
        <Text size="xs" c="dimmed" mt="sm">Solo cobros y pagos registrados aquí; no incluye asientos manuales sobre la cuenta contable.</Text>
      </Card>
    </Stack>
  )
}

/** Conciliación con el extracto del banco: lo inequívoco se casa al importar; el resto se casa o se descarta a mano. */
function Statement({ account }: { account: CashAccountDto }) {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const statement = useFetch<StatementView>(`/api/treasury/accounts/${account.id}/statement`)
  const [content, setContent] = useState('')
  const [choice, setChoice] = useState<Record<string, string>>({})
  const [dismissing, setDismissing] = useState<string | null>(null)
  const may = can(TreasuryPerms.Reconcile)
  const view = statement.data ?? { lines: NONE, unmatched: NONE }
  const m = (n: number) => money(n, account.currencyCode)

  const act = (line: string, what: string, body?: unknown) => run(async () => {
    await api.request(`/api/treasury/statement-lines/${line}/${what}`, { method: 'POST', body }); await statement.reload()
  })
  const upload = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const r = await api.request<{ imported: number; duplicates: number; matched: number }>(`/api/treasury/accounts/${account.id}/statement`, { method: 'POST', body: { content } })
    setContent(''); await statement.reload()
    notifications.show({ color: 'teal', autoClose: 8000, message: `${r.imported} movimientos importados, ${r.matched} casados; ${r.duplicates} ya estaban.` })
  }) }

  return (
    <Stack>
      {statement.err && <Alert color="red">{statement.err}</Alert>}
      {may && <Card>
        <form onSubmit={upload}><Stack gap="sm">
          <FileInput label="Archivo del extracto" placeholder="Elegir CSV o TXT" accept=".csv,.txt" clearable leftSection={<IconUpload size={16} />}
            onChange={(f) => { if (f) void f.text().then(setContent) }} />
          <Textarea label="Contenido" placeholder={'Fecha;Descripción;Referencia;Importe\n10/12/2026;Abono;OP123;1180.00'} value={content} onChange={(e) => setContent(e.currentTarget.value)} rows={4} required />
          <Text size="xs" c="dimmed">CSV con encabezados Fecha, Descripción, Referencia (opcional) e Importe (negativo si sale), o Cargo y Abono. Cargar de nuevo no duplica.</Text>
          <Group justify="flex-end"><Button type="submit" loading={busy} disabled={!content.trim()}>Importar extracto</Button></Group>
        </Stack></form>
      </Card>}
      <Card>
        {view.lines.length === 0 ? <Text c="dimmed" ta="center" py="md">No hay extracto importado.</Text> : <Table.ScrollContainer minWidth={720}><Table>
          <Table.Thead><Table.Tr><Table.Th>Fecha</Table.Th><Table.Th>Descripción</Table.Th><Table.Th>Referencia</Table.Th><Table.Th className="num">Importe</Table.Th><Table.Th>Conciliación</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{view.lines.map((l) => {
            const candidates = view.unmatched.filter((p) => p.amount === l.amount)
            return <Table.Tr key={l.id}><Table.Td>{date(l.date)}</Table.Td><Table.Td>{l.description}</Table.Td><Table.Td>{l.reference ?? ''}</Table.Td><Table.Td className="num">{m(l.amount)}</Table.Td>
              <Table.Td><Group gap="xs">
                {l.paymentNumber ? <><Badge color="teal" variant="light">{l.paymentNumber}</Badge>{may && <Button size="compact-sm" variant="subtle" onClick={() => void act(l.id, 'unmatch')}>Desvincular</Button>}</>
                  : l.dismissedReason ? <><Text size="sm" c="dimmed">Descartada: {l.dismissedReason}</Text>{may && <Button size="compact-sm" variant="subtle" onClick={() => void act(l.id, 'unmatch')}>Recuperar</Button>}</>
                  : !may ? <Text size="sm">Pendiente</Text> : <>
                    {candidates.length > 0 ? <>
                      <Select aria-label={`Movimiento para ${l.description}`} placeholder="Elegir movimiento…" size="xs" w={260} value={choice[l.id] ?? null} onChange={(v) => setChoice({ ...choice, [l.id]: v ?? '' })}
                        data={candidates.map((p) => ({ value: p.id, label: `${p.number} · ${date(p.date)} · ${p.partnerName}` }))} />
                      <Button size="compact-sm" disabled={!choice[l.id]} onClick={() => void act(l.id, 'match', { paymentId: choice[l.id] })}>Casar</Button></>
                      : <Text size="xs" c="dimmed">Sin movimiento de ese importe</Text>}
                    <Button size="compact-sm" variant="default" onClick={() => setDismissing(l.id)}>Descartar</Button></>}
              </Group></Table.Td></Table.Tr>
          })}</Table.Tbody>
        </Table></Table.ScrollContainer>}
        {view.unmatched.length > 0 && <Text size="sm" c="dimmed" mt="sm">En libros y no en el banco: {view.unmatched.map((p) => `${p.number} (${m(p.amount)})`).join(', ')}.</Text>}
      </Card>
      {dismissing && <ReasonModal title="Descartar la línea del extracto" hint="Por ejemplo: comisión registrada por asiento." busy={busy} onClose={() => setDismissing(null)}
        onConfirm={(reason) => act(dismissing, 'dismiss', { reason })} />}
    </Stack>
  )
}
