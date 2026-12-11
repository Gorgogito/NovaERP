import { useState } from 'react'
import { Alert, Badge, Button, Card, Group, Stack, Text } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus } from '@tabler/icons-react'
import { useNavigate } from 'react-router'
import { AccPerms, type JournalEntrySummary } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'

const NONE: never[] = []
const TAKE = 100

export default function Entries() {
  const { can } = useSession()
  const navigate = useNavigate()
  const [from, setFrom] = useState<string | null>(null)
  const [to, setTo] = useState<string | null>(null)
  const { api } = useSession()
  const { busy, run } = useAction()
  const params = new URLSearchParams({ take: String(TAKE) })
  if (from) params.set('from', from)
  if (to) params.set('to', to)
  const path = `/api/accounting/entries?${params}`
  const entries = useFetch<JournalEntrySummary[]>(path)
  // Tandas anteriores pedidas con «Cargar anteriores»; valen solo para el rango de fechas con que se pidieron.
  const [older, setOlder] = useState<{ path: string; rows: JournalEntrySummary[]; last: number }>({ path: '', rows: [], last: TAKE })
  const extra = older.path === path ? older : { path, rows: [], last: TAKE }
  const rows = [...(entries.data ?? NONE), ...extra.rows]
  const more = entries.data !== null && (extra.rows.length === 0 ? entries.data.length : extra.last) === TAKE
  const loadMore = () => void run(async () => {
    const page = await api.request<JournalEntrySummary[]>(`${path}&before=${encodeURIComponent(rows[rows.length - 1].number)}`)
    setOlder({ path, rows: [...extra.rows, ...page], last: page.length })
  })

  const columns: Column<JournalEntrySummary>[] = [
    { key: 'number', header: 'Número', value: (e) => e.number, nowrap: true, render: (e) => <>{e.number}{e.isReversed && <Badge ml="xs" color="gray" variant="light">Revertido</Badge>}</> },
    { key: 'date', header: 'Fecha', value: (e) => e.date, nowrap: true, render: (e) => date(e.date) },
    { key: 'description', header: 'Glosa', value: (e) => e.description },
    { key: 'total', header: 'Total', value: (e) => e.total, numeric: true, render: (e) => money(e.total) },
    { key: 'source', header: 'Origen', value: (e) => e.sourceType },
  ]
  return (
    <Stack>
      <PageHeader title="Asientos contables">
        {can(AccPerms.EntriesPost) && <Button leftSection={<IconPlus size={16} />} onClick={() => navigate('/contabilidad/asientos/nuevo')}>Nuevo asiento</Button>}
      </PageHeader>
      {entries.err && <Alert color="red">{entries.err}</Alert>}
      <Card>
        <DataTable data={rows} columns={columns} rowKey={(e) => e.id} loading={entries.loading} onRowClick={(e) => navigate(`/contabilidad/asientos/${e.id}`)}
          empty="No hay asientos en este rango."
          toolbar={<Group gap="xs">
            <DateInput placeholder="Desde" aria-label="Desde" clearable value={from} onChange={setFrom} maxDate={to ?? undefined} valueFormat="DD/MM/YYYY" w={140} />
            <DateInput placeholder="Hasta" aria-label="Hasta" clearable value={to} onChange={setTo} minDate={from ?? undefined} valueFormat="DD/MM/YYYY" w={140} />
          </Group>} />
        {more && <Group justify="center" mt="sm"><Button variant="default" loading={busy} onClick={loadMore}>Cargar asientos anteriores</Button></Group>}
        <Text size="xs" c="dimmed" mt="sm">Se muestran de más reciente a más antiguo; la búsqueda y el orden actúan sobre lo ya cargado.</Text>
      </Card>
    </Stack>
  )
}
