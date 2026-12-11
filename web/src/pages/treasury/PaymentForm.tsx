import { useState, type FormEvent } from 'react'
import { ActionIcon, Alert, Button, Card, Checkbox, Group, Loader, MultiSelect, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { notifications } from '@mantine/notifications'
import { IconTrash } from '@tabler/icons-react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { EDOC_STATUS, PAYMENT_METHODS, PERCEPTION_REGIMES, type CashAccountDto, type IgvRegimeStatus, type OpenItemDto, type PaymentSummary } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import { docName, KINDS, type Kind } from './labels'

interface Regime { retention?: number | string; perception?: number | string; certificate?: string; regime?: string; noRetention?: boolean }
const cents = (v: number) => Math.round(v * 100 + 1e-7) / 100
const NO_AGENT: IgvRegimeStatus = { retentionAgent: false, perceptionAgent: false, retentionRate: 0.03 }

/** Se llega con ?ids=… (documentos elegidos en la lista) o ?origen=… (el comprobante de venta o compra). */
export default function PaymentForm({ kind }: { kind: Kind }) {
  const [params] = useSearchParams()
  const items = useFetch<OpenItemDto[]>(`/api/treasury/open-items?kind=${kind}`)
  const accounts = useFetch<CashAccountDto[]>('/api/treasury/accounts')
  const agent = useFetch<IgvRegimeStatus>('/api/treasury/regimes')
  const err = items.err ?? accounts.err
  if (err) return <Alert color="red">{err}</Alert>
  if (!items.data || !accounts.data) return <Loader />
  const ids = params.get('ids')?.split(',') ?? []
  const origin = params.get('origen')
  const initial = items.data.filter((i) => !i.onHold && (ids.includes(i.id) || (origin !== null && i.sourceId === origin)))
  return <Form key={kind + params.toString()} kind={kind} items={items.data} accounts={accounts.data} agent={agent.data ?? NO_AGENT} initial={initial}
    back={origin && kind === 'payable' ? `/compras/facturas/${origin}` : KINDS[kind].base} />
}

function Form({ kind, items, accounts, agent, initial, back }: { kind: Kind; items: OpenItemDto[]; accounts: CashAccountDto[]; agent: IgvRegimeStatus; initial: OpenItemDto[]; back: string }) {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const text = KINDS[kind]
  const [amounts, setAmounts] = useState<Record<string, number | string>>(() => Object.fromEntries(initial.map((i) => [i.id, i.balance])))
  const [accountId, setAccountId] = useState<string | null>(null)
  const [method, setMethod] = useState('transfer')
  const [reference, setReference] = useState('')
  const [day, setDay] = useState<string | null>(todayPe())
  const [rate, setRate] = useState<number | string>('')
  const [acceptCash, setAcceptCash] = useState(false)
  const [regimes, setRegimes] = useState<Record<string, Regime>>({})

  const selected = Object.keys(amounts)
  const rows = selected.flatMap((id) => items.filter((i) => i.id === id))
  const account = accounts.find((a) => a.id === accountId)
  const currency = account?.currencyCode ?? rows[0]?.currencyCode ?? 'PEN'
  const total = selected.reduce((s, id) => s + (Number(amounts[id]) || 0), 0)
  // Retención y percepción del IGV: solo sobre facturas, y nunca en un depósito de detracción.
  const regimeRows = method === 'detraction' ? [] : rows.filter((i) => i.docType === '01' && i.balance > 0)
  const regimeSum = (k: 'retention' | 'perception') => regimeRows.reduce((s, i) => s + (Number(regimes[i.id]?.[k]) || 0), 0)
  const retention = regimeSum('retention'), perception = regimeSum('perception')
  const setRegime = (id: string, patch: Regime) => setRegimes((all) => ({ ...all, [id]: { ...all[id], ...patch } }))
  // Retención de renta que se descontará al pagar (misma regla que el servidor: sobre el acumulado pagado).
  const withheld = kind === 'payable' ? rows.reduce((sum, i) => {
    const value = Number(amounts[i.id])
    if (!i.withholdingRate || !(value > 0)) return sum
    const paid = i.amount + i.adjusted - i.balance
    return sum + cents((paid + value) * i.withholdingRate) - cents(paid * i.withholdingRate)
  }, 0) : 0

  const choose = (ids: string[]) => setAmounts((all) => Object.fromEntries(ids.map((id) => {
    const i = items.find((x) => x.id === id)!
    return [id, all[id] ?? (method === 'detraction' ? i.detractionPending : i.balance)]
  })))
  // Al elegir el depósito de detracción, el importe propuesto es lo que falta depositar de cada documento.
  const chooseMethod = (m: string) => {
    setMethod(m)
    if (m !== 'detraction' && method !== 'detraction') return
    setAmounts(Object.fromEntries(rows.map((i) => [i.id, m === 'detraction' ? i.detractionPending : i.balance])))
  }

  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const p = await api.request<PaymentSummary>('/api/treasury/payments', { method: 'POST', body: {
      date: day, accountId, method, reference: reference || null, acceptNonDeductible: method === 'cash' && acceptCash,
      exchangeRate: currency === 'PEN' || rate === '' ? null : Number(rate),
      lines: selected.map((openItemId) => {
        const g = regimeRows.some((i) => i.id === openItemId) ? regimes[openItemId] : undefined
        return { openItemId, amount: Number(amounts[openItemId]), retention: Number(g?.retention) || 0, perception: Number(g?.perception) || 0, certificate: g?.certificate || null, noRetention: kind === 'payable' && !!g?.noRetention,
          perceptionRegime: kind === 'receivable' && Number(g?.perception) > 0 ? g?.regime || '01' : null }
      }) } })
    notifications.show({ color: 'teal', autoClose: 8000, message: `${p.flow === 'in' ? 'Cobro' : 'Pago'} ${p.number} registrado por ${money(p.amount, p.currencyCode)}.`
      + (p.electronicNumber ? ` Comprobante ${p.electronicNumber}: ${EDOC_STATUS[p.electronicStatus ?? ''] ?? p.electronicStatus}.` : '') })
    navigate(back)
  }) }

  return (
    <form onSubmit={submit}>
      <Stack>
        <PageHeader title={text.verb} back={{ to: back, label: 'Volver' }} />
        <Card>
          <MultiSelect label="Documentos" placeholder={selected.length ? undefined : 'Buscar por número o nombre…'} searchable value={selected} onChange={choose} nothingFoundMessage="Sin coincidencias"
            data={items.filter((i) => !i.onHold).map((i) => ({ value: i.id, label: `${i.number} · ${i.partnerName}` }))} />
          {rows.length === 0 ? <Text size="sm" c="dimmed" mt="sm">Elija al menos un documento con saldo.</Text> : <Table.ScrollContainer minWidth={560} mt="sm">
            <Table>
              <Table.Thead><Table.Tr><Table.Th>Documento</Table.Th><Table.Th>{text.partner}</Table.Th><Table.Th className="num">Saldo</Table.Th><Table.Th w={160}>Importe</Table.Th><Table.Th w={40} /></Table.Tr></Table.Thead>
              <Table.Tbody>{rows.map((i) => <Table.Tr key={i.id}>
                <Table.Td>{docName(i)}</Table.Td><Table.Td>{i.partnerName}</Table.Td><Table.Td className="num">{money(i.balance, i.currencyCode)}</Table.Td>
                <Table.Td><NumberInput aria-label={`Importe ${i.number}`} value={amounts[i.id]} onChange={(v) => setAmounts((all) => ({ ...all, [i.id]: v }))} decimalScale={2} thousandSeparator="," hideControls required /></Table.Td>
                <Table.Td><ActionIcon variant="subtle" color="red" aria-label={`Quitar ${i.number}`} onClick={() => choose(selected.filter((x) => x !== i.id))}><IconTrash size={16} /></ActionIcon></Table.Td>
              </Table.Tr>)}</Table.Tbody>
            </Table>
          </Table.ScrollContainer>}
        </Card>

        <Card>
          <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
            <Select label="Caja o banco" placeholder="Elegir cuenta" required value={accountId} onChange={setAccountId}
              data={accounts.filter((a) => a.isActive).map((a) => ({ value: a.id, label: `${a.code} · ${a.name}${a.currencyCode === 'PEN' ? '' : ` (${a.currencyCode})`}` }))} />
            <Select label="Medio" value={method} allowDeselect={false} onChange={(v) => v && chooseMethod(v)} data={Object.entries(PAYMENT_METHODS).map(([value, label]) => ({ value, label }))} />
            <TextInput label={method === 'detraction' ? 'N.º de constancia' : 'N.º de operación'} required={method === 'detraction'} value={reference} onChange={(e) => setReference(e.currentTarget.value)} maxLength={60} />
            <DateInput label="Fecha" required value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" />
            {account && account.currencyCode !== 'PEN' && <NumberInput label="Tipo de cambio" placeholder="El de la SBS" value={rate} onChange={setRate} min={0} decimalScale={4} hideControls />}
          </SimpleGrid>
          {kind === 'payable' && method === 'cash' && <Checkbox mt="md" checked={acceptCash} onChange={(e) => setAcceptCash(e.currentTarget.checked)}
            label="Pagar en efectivo aunque supere el umbral de bancarización (sin deducción ni crédito fiscal)" />}
        </Card>

        {regimeRows.length > 0 && <Card>
          <Title order={4} mb="xs">Retención o percepción del IGV</Title>
          <Text size="xs" c="dimmed" mb="sm">{kind === 'payable' && agent.retentionAgent
            ? 'Como agente de retención, retenga en cada pago a una factura de más de S/ 700 o marque «Sin retención» si la operación no está sujeta (por ejemplo, exonerada).' : 'Opcional.'}</Text>
          <Stack>{regimeRows.map((i) => {
            const g = regimes[i.id] ?? {}
            const regime = g.regime || '01'
            const amount = Number(amounts[i.id]) || 0
            // Cuando la empresa retiene o percibe, el número del comprobante lo pone el sistema.
            const own = kind === 'payable' ? Number(g.retention) > 0 && agent.retentionAgent : Number(g.perception) > 0
            return <Group key={i.id} align="flex-end" gap="xs">
              <Text size="sm" fw={600} miw={110} pb={8}>{i.number}</Text>
              <NumberInput label="Retención" value={g.retention ?? ''} onChange={(v) => setRegime(i.id, { retention: v })} min={0} decimalScale={2} hideControls w={120} />
              <Button variant="default" onClick={() => setRegime(i.id, { retention: cents(amount * agent.retentionRate), perception: '' })}>{cents(agent.retentionRate * 100)} %</Button>
              <NumberInput label="Percepción" value={g.perception ?? ''} onChange={(v) => setRegime(i.id, { perception: v })} min={0} decimalScale={2} hideControls w={120} />
              {kind === 'receivable' && agent.perceptionAgent && <>
                <Select label="Régimen" value={regime} allowDeselect={false} onChange={(v) => v && setRegime(i.id, { regime: v, perception: '' })}
                  data={Object.entries(PERCEPTION_REGIMES).map(([value, v]) => ({ value, label: v.name }))} />
                <Button variant="default" onClick={() => setRegime(i.id, { perception: cents(amount * PERCEPTION_REGIMES[regime].rate), retention: '' })}>Percibir</Button></>}
              {kind === 'payable' && agent.retentionAgent && <Checkbox label="Sin retención" checked={!!g.noRetention} onChange={(e) => setRegime(i.id, { noRetention: e.currentTarget.checked })} pb={8} />}
              {own ? <Text size="xs" c="dimmed" pb={8}>El comprobante se emite al registrar.</Text>
                : <TextInput label="N.º de comprobante" value={g.certificate ?? ''} onChange={(e) => setRegime(i.id, { certificate: e.currentTarget.value })} maxLength={20} />}
            </Group>
          })}</Stack>
        </Card>}

        <Card>
          <Stack gap={2} align="flex-end">
            {withheld > 0 && <Text size="sm">Retención de renta {money(withheld, currency)}</Text>}
            {retention > 0 && <Text size="sm">Retención del IGV {money(retention, currency)}</Text>}
            {perception > 0 && <Text size="sm">Percepción del IGV {money(perception, currency)}</Text>}
            <Text size="xl" fw={700}>Total {money(Math.abs(total), currency)}</Text>
            {(withheld > 0 || retention > 0 || perception > 0) && <Text fw={600}>{kind === 'receivable' ? 'Entra a caja' : 'Sale de caja'} {money(Math.abs(total) - withheld - retention + perception, currency)}</Text>}
          </Stack>
        </Card>
        <Group justify="flex-end">
          <Button variant="default" component={Link} to={back}>Cancelar</Button>
          <Button type="submit" loading={busy} disabled={!accountId || selected.length === 0}>{text.verb}</Button>
        </Group>
      </Stack>
    </form>
  )
}
