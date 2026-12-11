import { useState } from 'react'
import { Alert, Button, Card, Group, Select, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import type { BalanceSheetDto, IncomeStatementDto, LedgerDto, StatementSection, TrialBalanceDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction } from '../../ui/hooks'
import { date, money } from '../../ui/format'

type Kind = 'trial' | 'ledger' | 'income' | 'balance'
const KINDS = [
  { value: 'trial', label: 'Balance de comprobación' }, { value: 'ledger', label: 'Libro mayor' },
  { value: 'income', label: 'Estado de resultados' }, { value: 'balance', label: 'Estado de situación' },
]

const Section = ({ s }: { s: StatementSection }) => (
  <Stack gap="xs">
    <Title order={5}>{s.title}</Title>
    <Table.ScrollContainer minWidth={400}><Table><Table.Tbody>
      {s.lines.map((l) => <Table.Tr key={l.accountCode}><Table.Td>{l.accountCode} · {l.accountName}</Table.Td><Table.Td className="num">{money(l.amount)}</Table.Td></Table.Tr>)}
      <Table.Tr><Table.Th>Total</Table.Th><Table.Th className="num">{money(s.total)}</Table.Th></Table.Tr>
    </Table.Tbody></Table></Table.ScrollContainer>
  </Stack>
)

export default function Reports() {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [kind, setKind] = useState<Kind>('trial')
  const [from, setFrom] = useState<string | null>(`${todayPe().slice(0, 4)}-01-01`)
  const [to, setTo] = useState<string | null>(todayPe())
  const [account, setAccount] = useState('101')
  const [err, setErr] = useState<string | null>(null)
  const [result, setResult] = useState<unknown>(null)

  const generate = async () => {
    setErr(null); setResult(null)
    if (!to || (kind !== 'balance' && !from)) { setErr('Indique las fechas.'); return }
    const q = { trial: `trial-balance?from=${from}&to=${to}`, ledger: `ledger?account=${encodeURIComponent(account)}&from=${from}&to=${to}`, income: `income-statement?from=${from}&to=${to}`, balance: `balance-sheet?asOf=${to}` }[kind]
    await run(async () => setResult(await api.request(`/api/accounting/reports/${q}`)))
  }
  const tb = kind === 'trial' ? (result as TrialBalanceDto | null) : null
  const lg = kind === 'ledger' ? (result as LedgerDto | null) : null
  const is = kind === 'income' ? (result as IncomeStatementDto | null) : null
  const bs = kind === 'balance' ? (result as BalanceSheetDto | null) : null

  return (
    <Stack>
      <PageHeader title="Reportes contables" />
      <Card>
        <Group align="flex-end">
          <Select label="Reporte" value={kind} allowDeselect={false} data={KINDS} onChange={(v) => { if (v) { setKind(v as Kind); setResult(null); setErr(null) } }} w={240} />
          {kind === 'ledger' && <TextInput label="Cuenta" value={account} onChange={(e) => setAccount(e.currentTarget.value)} w={120} />}
          {kind !== 'balance' && <DateInput label="Desde" value={from} onChange={setFrom} maxDate={to ?? undefined} valueFormat="DD/MM/YYYY" w={150} />}
          <DateInput label={kind === 'balance' ? 'Al' : 'Hasta'} value={to} onChange={setTo} minDate={kind === 'balance' ? undefined : from ?? undefined} valueFormat="DD/MM/YYYY" w={150} />
          <Button loading={busy} onClick={() => void generate()}>Generar</Button>
        </Group>
      </Card>
      {err && <Alert color="red">{err}</Alert>}
      {tb && <Card><Table.ScrollContainer minWidth={640}><Table>
        <Table.Thead><Table.Tr><Table.Th>Cuenta</Table.Th><Table.Th className="num">Debe</Table.Th><Table.Th className="num">Haber</Table.Th><Table.Th className="num">Saldo deudor</Table.Th><Table.Th className="num">Saldo acreedor</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>{tb.rows.map((r) => <Table.Tr key={r.accountCode}><Table.Td>{r.accountCode} · {r.accountName}</Table.Td><Table.Td className="num">{money(r.debit)}</Table.Td><Table.Td className="num">{money(r.credit)}</Table.Td><Table.Td className="num">{money(r.balanceDebit)}</Table.Td><Table.Td className="num">{money(r.balanceCredit)}</Table.Td></Table.Tr>)}</Table.Tbody>
        <Table.Tfoot><Table.Tr><Table.Th>Totales</Table.Th><Table.Th className="num">{money(tb.totalDebit)}</Table.Th><Table.Th className="num">{money(tb.totalCredit)}</Table.Th><Table.Th /><Table.Th /></Table.Tr></Table.Tfoot>
      </Table></Table.ScrollContainer></Card>}
      {lg && <Card><Stack gap="xs">
        <Title order={4}>{lg.accountCode} · {lg.accountName}</Title>
        <Text size="sm">Saldo inicial: {money(lg.openingBalance)}</Text>
        <Table.ScrollContainer minWidth={640}><Table>
          <Table.Thead><Table.Tr><Table.Th>Fecha</Table.Th><Table.Th>Asiento</Table.Th><Table.Th>Glosa</Table.Th><Table.Th className="num">Debe</Table.Th><Table.Th className="num">Haber</Table.Th><Table.Th className="num">Saldo</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{lg.rows.map((r, i) => <Table.Tr key={i}><Table.Td>{date(r.date)}</Table.Td><Table.Td>{r.entryNumber}</Table.Td><Table.Td>{r.description}</Table.Td><Table.Td className="num">{money(r.debit)}</Table.Td><Table.Td className="num">{money(r.credit)}</Table.Td><Table.Td className="num">{money(r.balance)}</Table.Td></Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>
        <Text fw={600}>Saldo final: {money(lg.closingBalance)}</Text>
      </Stack></Card>}
      {is && <Card><Stack><Section s={is.income} /><Section s={is.expenses} /><Title order={4}>Resultado: {money(is.netResult)}</Title></Stack></Card>}
      {bs && <Card><Stack><Section s={bs.assets} /><Section s={bs.liabilities} /><Section s={bs.equity} />
        <Text size="sm">Resultado acumulado del ejercicio: {money(bs.periodResult)}</Text>
        <Text size="sm">Activo {money(bs.totalAssets)} · Pasivo + Patrimonio + Resultado {money(bs.totalLiabilitiesAndEquity)}</Text></Stack></Card>}
      <Text size="xs" c="dimmed">Formatos de trabajo; no son los formatos oficiales para SUNAT/SMV.</Text>
    </Stack>
  )
}
