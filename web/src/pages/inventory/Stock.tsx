import { useMemo, useState } from 'react'
import { Alert, Card, Select, Stack, Text } from '@mantine/core'
import { useNavigate } from 'react-router'
import type { StockRow } from '../../api/types'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import { quantity, unitCost } from './labels'

const NONE: never[] = []
const columns: Column<StockRow>[] = [
  { key: 'code', header: 'Código', nowrap: true, value: (r) => r.itemCode },
  { key: 'name', header: 'Artículo', value: (r) => r.itemName },
  { key: 'warehouse', header: 'Almacén', value: (r) => r.warehouseCode },
  { key: 'quantity', header: 'Cantidad', numeric: true, value: (r) => r.quantity, render: (r) => quantity(r.quantity) },
  { key: 'cost', header: 'Costo promedio', numeric: true, value: (r) => r.averageCost, render: (r) => unitCost(r.averageCost) },
  { key: 'value', header: 'Valor', numeric: true, value: (r) => r.value, render: (r) => money(r.value) },
]

export default function Stock() {
  const navigate = useNavigate()
  const stock = useFetch<StockRow[]>('/api/inventory/stock')
  const [warehouse, setWarehouse] = useState<string | null>(null)
  const warehouses = useMemo(() => [...new Set((stock.data ?? NONE).map((r: StockRow) => r.warehouseCode))].sort(), [stock.data])
  const rows = useMemo(() => (stock.data ?? NONE).filter((r: StockRow) => !warehouse || r.warehouseCode === warehouse), [stock.data, warehouse])
  const total = rows.reduce((s, r: StockRow) => s + r.value, 0)

  return (
    <Stack>
      <PageHeader title="Existencias" />
      {stock.err && <Alert color="red">{stock.err}</Alert>}
      <Card w={{ base: '100%', sm: 320 }}>
        <Text size="sm" c="dimmed">Valor del inventario (costo promedio){warehouse ? ` · ${warehouse}` : ''}</Text>
        <Text size="xl" fw={700}>{money(total)}</Text>
      </Card>
      <Card>
        <DataTable data={rows} columns={columns} rowKey={(r) => r.itemId + r.warehouseId} loading={stock.loading}
          onRowClick={(r) => navigate(`/inventario/kardex/${r.itemId}/${r.warehouseId}`)} empty="No hay existencias. Ingrese mercadería con una compra o un movimiento."
          toolbar={<Select aria-label="Filtrar por almacén" placeholder="Todos los almacenes" clearable value={warehouse} onChange={setWarehouse} data={warehouses} />} />
        <Text size="xs" c="dimmed" mt="sm">Pulse una fila para ver su kardex.</Text>
      </Card>
    </Stack>
  )
}
