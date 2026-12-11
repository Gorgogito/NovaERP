import { useState } from 'react'
import { Alert, Card, Group, Loader, SimpleGrid, Stack, Table, Text } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { useParams } from 'react-router'
import type { KardexDto } from '../../api/types'
import { todayPe } from '../../dates'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'
import { date, money } from '../../ui/format'
import { quantity, unitCost } from './labels'

export default function Kardex() {
  const { itemId, warehouseId } = useParams()
  const [from, setFrom] = useState<string | null>(`${todayPe().slice(0, 4)}-01-01`)
  const [to, setTo] = useState<string | null>(todayPe())
  const kardex = useFetch<KardexDto>(from && to ? `/api/inventory/kardex?itemId=${itemId}&warehouseId=${warehouseId}&from=${from}&to=${to}` : null)
  const k = kardex.data

  return (
    <Stack>
      <PageHeader title={k ? `Kardex · ${k.itemCode} ${k.itemName}` : 'Kardex'} back={{ to: '/inventario/existencias', label: 'Existencias' }} />
      <Group>
        <DateInput label="Desde" value={from} onChange={setFrom} maxDate={to ?? undefined} valueFormat="DD/MM/YYYY" />
        <DateInput label="Hasta" value={to} onChange={setTo} minDate={from ?? undefined} valueFormat="DD/MM/YYYY" />
        {k && <Text size="sm" c="dimmed" pt={26}>Almacén {k.warehouseCode}</Text>}
      </Group>
      {kardex.err && <Alert color="red">{kardex.err}</Alert>}
      {kardex.loading && <Loader />}
      {k && <>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <Card><Text size="sm" c="dimmed">Saldo inicial</Text><Text size="xl" fw={700}>{quantity(k.openingQuantity)} u · {money(k.openingValue)}</Text></Card>
          <Card><Text size="sm" c="dimmed">Saldo final</Text><Text size="xl" fw={700}>{quantity(k.closingQuantity)} u · {money(k.closingValue)}</Text></Card>
        </SimpleGrid>
        <Card>
          {k.rows.length === 0 ? <Text c="dimmed" ta="center" py="md">Sin movimientos en el rango.</Text> : <Table.ScrollContainer minWidth={720}><Table>
            <Table.Thead><Table.Tr>
              <Table.Th>Fecha</Table.Th><Table.Th>Movimiento</Table.Th><Table.Th className="num">Entrada</Table.Th><Table.Th className="num">Salida</Table.Th>
              <Table.Th className="num">Costo unit.</Table.Th><Table.Th className="num">Valor</Table.Th><Table.Th className="num">Saldo cant.</Table.Th><Table.Th className="num">Saldo valor</Table.Th>
            </Table.Tr></Table.Thead>
            <Table.Tbody>{k.rows.map((r, i) => <Table.Tr key={i}>
              <Table.Td>{date(r.date)}</Table.Td><Table.Td>{r.number}</Table.Td><Table.Td className="num">{r.quantityIn ? quantity(r.quantityIn) : ''}</Table.Td><Table.Td className="num">{r.quantityOut ? quantity(r.quantityOut) : ''}</Table.Td>
              <Table.Td className="num">{unitCost(r.unitCost)}</Table.Td><Table.Td className="num">{money(r.valueDelta)}</Table.Td><Table.Td className="num">{quantity(r.balanceQuantity)}</Table.Td><Table.Td className="num">{money(r.balanceValue)}</Table.Td>
            </Table.Tr>)}</Table.Tbody>
          </Table></Table.ScrollContainer>}
        </Card>
      </>}
    </Stack>
  )
}
