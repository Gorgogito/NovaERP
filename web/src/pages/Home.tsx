import { Anchor, Card, Group, SimpleGrid, Skeleton, Stack, Table, Text, Title, Tooltip, VisuallyHidden } from '@mantine/core'
import { Link, useNavigate } from 'react-router'
import { ApprPerms, DOC_NAME, EInvPerms, SalesPerms, TreasuryPerms, type InvoiceSummary, type OpenItemDto, type OrderSummary, type SalesMonth } from '../api/types'
import { useSession } from '../session'
import { useFetch, useList } from '../ui/hooks'
import { date, money } from '../ui/format'
import PageHeader from '../ui/PageHeader'

const MONTHS = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'set', 'oct', 'nov', 'dic']
const monthName = (m: string) => `${MONTHS[Number(m.slice(5)) - 1]} ${m.slice(2, 4)}`

function Stat({ label, value, hint, to, loading, tone }: { label: string; value: string; hint: string; to: string; loading: boolean; tone?: string }) {
  return (
    <Card component={Link} to={to}>
      <Text size="sm" c="dimmed">{label}</Text>
      {loading ? <Skeleton height={32} my={4} /> : <Text fz={28} fw={700}>{value}</Text>}
      <Text size="sm" c={tone ?? 'dimmed'}>{hint}</Text>
    </Card>
  )
}

/** Saldo en soles al tipo de cambio de cada documento, y cuánto de él está vencido. */
function totals(items: OpenItemDto[] | null) {
  let all = 0, overdue = 0
  for (const i of items ?? []) {
    const local = i.balance * (i.exchangeRate || 1)
    all += local
    if (i.daysOverdue > 0) overdue += local
  }
  return { all, overdue }
}

export default function Home() {
  const { me, can } = useSession()
  const navigate = useNavigate()
  const months = useFetch<SalesMonth[]>(can(SalesPerms.Read) ? '/api/sales/summary?months=6' : null)
  const invoices = useFetch<InvoiceSummary[]>(can(SalesPerms.Read) ? '/api/sales/invoices?take=6' : null)
  const confirmed = useList<OrderSummary>(can(SalesPerms.Read) ? '/api/sales/orders?status=confirmed' : null)
  const receivable = useFetch<OpenItemDto[]>(can(TreasuryPerms.Read) ? '/api/treasury/open-items?kind=receivable' : null)
  const payable = useFetch<OpenItemDto[]>(can(TreasuryPerms.Read) ? '/api/treasury/open-items?kind=payable' : null)
  const inbox = useFetch<unknown[]>(can(ApprPerms.Decide) ? '/api/approvals/inbox' : null)
  const rejected = useFetch<unknown[]>(can(EInvPerms.Read) ? '/api/einvoicing/documents?status=rejected&take=200' : null)

  const current = months.data?.at(-1), previous = months.data?.at(-2)
  const delta = current && previous && previous.total > 0 ? Math.round((current.total / previous.total - 1) * 100) : null
  const rec = totals(receivable.data), pay = totals(payable.data)
  const max = Math.max(1, ...(months.data ?? []).map((m) => m.total))
  const pending: { label: string; count: number; to: string }[] = [
    ...(can(SalesPerms.Read) && !confirmed.loading && !confirmed.err ? [{ label: 'Pedidos confirmados por facturar', count: confirmed.server.total, to: '/ventas' }] : []),
    ...(inbox.data ? [{ label: 'Aprobaciones que esperan su decisión', count: inbox.data.length, to: '/aprobaciones' }] : []),
    ...(rejected.data ? [{ label: 'Comprobantes rechazados por SUNAT (incluye los ya resueltos)', count: rejected.data.length, to: '/facturacion' }] : []),
  ]

  return (
    <Stack gap="lg">
      <PageHeader title={`Hola, ${me?.displayName ?? ''}`} />
      <SimpleGrid cols={{ base: 1, sm: 3 }}>
        {can(SalesPerms.Read) && <Stat label="Ventas netas del mes" to="/ventas/comprobantes" loading={months.loading}
          value={money(current?.total ?? 0)} hint={months.err ?? (delta === null ? `${current?.documents ?? 0} comprobante${current?.documents === 1 ? "" : "s"}` : `${delta >= 0 ? '▲' : '▼'} ${Math.abs(delta)} % frente al mes anterior`)} />}
        {can(TreasuryPerms.Read) && <Stat label="Por cobrar" to="/cobranzas" loading={receivable.loading} value={money(rec.all)}
          hint={receivable.err ?? (rec.overdue > 0 ? `${money(rec.overdue)} vencido` : 'Nada vencido')} tone={rec.overdue > 0 ? 'red' : undefined} />}
        {can(TreasuryPerms.Read) && <Stat label="Por pagar" to="/pagos" loading={payable.loading} value={money(pay.all)}
          hint={payable.err ?? (pay.overdue > 0 ? `${money(pay.overdue)} vencido` : 'Nada vencido')} tone={pay.overdue > 0 ? 'red' : undefined} />}
      </SimpleGrid>

      <SimpleGrid cols={{ base: 1, md: 2 }}>
        {months.data && <Card>
          <Title order={4}>Ventas netas por mes</Title>
          <Text size="sm" c="dimmed" mb="md">Soles, con IGV</Text>
          <div className="bar-chart" aria-hidden>
            {months.data.map((m, i) => <Tooltip key={m.month} label={`${monthName(m.month)}: ${money(m.total)} · ${m.documents} comprobante${m.documents === 1 ? "" : "s"}`}>
              <div className="bar-slot">
                {i === months.data!.length - 1 && <Text size="xs" fw={600} style={{ whiteSpace: "nowrap" }}>{money(m.total)}</Text>}
                <div className="bar" style={{ height: `${(Math.max(0, m.total) / max) * 82}%` }} />
              </div>
            </Tooltip>)}
          </div>
          <Group gap={2} grow mt={4} aria-hidden>{months.data.map((m) => <Text key={m.month} size="xs" c="dimmed" ta="center">{monthName(m.month)}</Text>)}</Group>
          <VisuallyHidden><table><caption>Ventas netas por mes</caption><tbody>{months.data.map((m) => <tr key={m.month}><th>{monthName(m.month)}</th><td>{money(m.total)}</td></tr>)}</tbody></table></VisuallyHidden>
        </Card>}
        {pending.length > 0 && <Card>
          <Title order={4} mb="md">Pendientes</Title>
          <Stack gap="sm">{pending.map((p) => <Group key={p.label} justify="space-between" wrap="nowrap">
            <Anchor component={Link} to={p.to} size="sm">{p.label}</Anchor>
            <Text fw={700} c={p.count ? undefined : 'dimmed'}>{p.count}</Text>
          </Group>)}</Stack>
        </Card>}
      </SimpleGrid>

      {invoices.data && <Card>
        <Group justify="space-between" mb="sm"><Title order={4}>Últimos comprobantes</Title><Anchor component={Link} to="/ventas/comprobantes" size="sm">Ver todos</Anchor></Group>
        {invoices.data.length === 0 ? <Text c="dimmed">Todavía no se emitió ningún comprobante.</Text> : <Table.ScrollContainer minWidth={500}>
          <Table><Table.Tbody>{invoices.data.map((i) => <Table.Tr key={i.id} className="row-link" onClick={() => navigate(`/ventas/comprobantes/${i.id}`)}>
            <Table.Td><Anchor component={Link} to={`/ventas/comprobantes/${i.id}`} size="sm">{DOC_NAME[i.docTypeCode]} {i.number}</Anchor></Table.Td>
            <Table.Td>{i.partnerName}</Table.Td><Table.Td>{date(i.issueDate)}</Table.Td><Table.Td className="num">{money(i.total, i.currencyCode)}</Table.Td>
          </Table.Tr>)}</Table.Tbody></Table>
        </Table.ScrollContainer>}
      </Card>}
    </Stack>
  )
}
