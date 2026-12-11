import { useState } from 'react'
import { Alert, Badge, Button, Card, Loader, SimpleGrid, Stack, Table, Text } from '@mantine/core'
import { useParams } from 'react-router'
import { InvPerms, type MovementDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { kindName, quantity, unitCost } from './labels'

export default function MovementView() {
  const { id } = useParams()
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const movement = useFetch<MovementDto>(`/api/inventory/movements/${id}`)
  const [reversing, setReversing] = useState(false)
  const m = movement.data
  if (movement.err) return <Alert color="red">{movement.err}</Alert>
  if (!m) return <Loader />
  // Los movimientos de ventas y compras se anulan desde su documento: así se deshace también el asiento.
  const manual = m.sourceType === 'manual'

  return (
    <Stack>
      <PageHeader title={m.number} back={{ to: '/inventario/movimientos', label: 'Movimientos' }}
        badges={<><Badge variant="outline" color="gray">{kindName(m.kind)}</Badge>{m.isReversed && <Badge color="gray" variant="light">Revertido</Badge>}</>}>
        {can(InvPerms.Post) && manual && !m.isReversed && m.kind !== 'reversal' && <Button variant="subtle" color="red" onClick={() => setReversing(true)}>Revertir</Button>}
      </PageHeader>
      <Card>
        <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
          <div><Text size="xs" c="dimmed">Fecha</Text><Text>{date(m.date)}</Text></div>
          <div><Text size="xs" c="dimmed">Motivo</Text><Text>{m.reason || '—'}</Text></div>
        </SimpleGrid>
        <Table.ScrollContainer minWidth={560}><Table>
          <Table.Thead><Table.Tr><Table.Th>Artículo</Table.Th><Table.Th>Almacén</Table.Th><Table.Th className="num">Cantidad</Table.Th><Table.Th className="num">Costo unit.</Table.Th><Table.Th className="num">Valor</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{m.lines.map((l) => <Table.Tr key={l.lineNo}>
            <Table.Td>{l.itemCode} · {l.itemName}</Table.Td><Table.Td>{l.warehouseCode}</Table.Td><Table.Td className="num">{quantity(l.quantityDelta)}</Table.Td><Table.Td className="num">{unitCost(l.unitCost)}</Table.Td><Table.Td className="num">{money(l.valueDelta)}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>
        {!manual && <Text size="xs" c="dimmed" mt="sm">Generado por un documento de ventas o compras: se anula desde ese documento.</Text>}
      </Card>
      {reversing && <ReasonModal title={`Revertir ${m.number}`} busy={busy} onClose={() => setReversing(false)}
        onConfirm={(reason) => run(async () => { await api.request(`/api/inventory/movements/${m.id}/reverse`, { method: 'POST', body: { date: null, reason } }); await movement.reload() }, 'Movimiento revertido.')} />}
    </Stack>
  )
}
