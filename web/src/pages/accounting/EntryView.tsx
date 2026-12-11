import { useState } from 'react'
import { Alert, Badge, Button, Card, Loader, SimpleGrid, Stack, Table, Text } from '@mantine/core'
import { useParams } from 'react-router'
import { AccPerms, type JournalEntryDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'

export default function EntryView() {
  const { id } = useParams()
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const entry = useFetch<JournalEntryDto>(`/api/accounting/entries/${id}`)
  const [reversing, setReversing] = useState(false)
  const e = entry.data
  if (entry.err) return <Alert color="red">{entry.err}</Alert>
  if (!e) return <Loader />
  return (
    <Stack>
      <PageHeader title={e.number} back={{ to: '/contabilidad/asientos', label: 'Asientos' }}
        badges={<>{e.isReversed && <Badge color="gray" variant="light">Revertido</Badge>}{e.reversesId && <Badge color="gray" variant="outline">Contra-asiento</Badge>}</>}>
        {can(AccPerms.EntriesPost) && !e.isReversed && !e.reversesId && <Button variant="subtle" color="red" onClick={() => setReversing(true)}>Revertir con contra-asiento</Button>}
      </PageHeader>
      <Card>
        <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
          <div><Text size="xs" c="dimmed">Fecha</Text><Text>{date(e.date)}</Text></div>
          <div><Text size="xs" c="dimmed">Glosa</Text><Text>{e.description}</Text></div>
          <div><Text size="xs" c="dimmed">Origen</Text><Text>{e.sourceType}</Text></div>
        </SimpleGrid>
        <Table.ScrollContainer minWidth={480}><Table>
          <Table.Thead><Table.Tr><Table.Th>Cuenta</Table.Th><Table.Th className="num">Debe</Table.Th><Table.Th className="num">Haber</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{e.lines.map((l) => <Table.Tr key={l.lineNo}>
            <Table.Td>{l.accountCode} · {l.accountName}</Table.Td><Table.Td className="num">{l.debit ? money(l.debit) : ''}</Table.Td><Table.Td className="num">{l.credit ? money(l.credit) : ''}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
          <Table.Tfoot><Table.Tr><Table.Th>Total</Table.Th><Table.Th className="num">{money(e.totalDebit)}</Table.Th><Table.Th className="num">{money(e.totalCredit)}</Table.Th></Table.Tr></Table.Tfoot>
        </Table></Table.ScrollContainer>
      </Card>
      {reversing && <ReasonModal title={`Revertir ${e.number}`} busy={busy} onClose={() => setReversing(false)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/accounting/entries/${e.id}/reverse`, { method: 'POST', body: { date: null, reason } }); await entry.reload() }, 'Asiento revertido.')} />}
    </Stack>
  )
}
