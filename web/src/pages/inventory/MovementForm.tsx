import { useState, type FormEvent } from 'react'
import { ActionIcon, Alert, Button, Card, Group, NumberInput, Select, SimpleGrid, Stack, Table, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { MOVEMENT_KINDS, type ItemDto, type MovementDto, type StockRow, type WarehouseDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import RecordSelect from '../../ui/RecordSelect'
import { itemLabel, useRecords } from '../../ui/records'
import { quantity } from './labels'

interface Line { key: number; itemId: string; warehouseId: string; toWarehouseId: string; quantity: number | string; unitCost: number | string }
let nextKey = 0
const blank = (): Line => ({ key: ++nextKey, itemId: '', warehouseId: '', toWarehouseId: '', quantity: '', unitCost: '' })

export default function MovementForm() {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const warehouses = useFetch<WarehouseDto[]>('/api/inventory/warehouses')
  const stock = useFetch<StockRow[]>('/api/inventory/stock')
  const [kind, setKind] = useState('receipt')
  const [day, setDay] = useState<string | null>(todayPe())
  const [reason, setReason] = useState('')
  const [lines, setLines] = useState<Line[]>([blank()])
  const [tried, setTried] = useState(false)
  const items = useRecords<ItemDto>('/api/masterdata/items', lines.map((l) => l.itemId))

  const needsCost = kind === 'receipt' || kind === 'adjustment_in'
  const isTransfer = kind === 'transfer'
  const isAdjustment = kind.startsWith('adjustment')
  const set = (key: number, p: Partial<Line>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...p } : l)))
  const activeWarehouses = (warehouses.data ?? []).filter((w) => w.isActive).map((w) => ({ value: w.id, label: w.code }))
  const available = (l: Line) => stock.data?.find((s) => s.itemId === l.itemId && s.warehouseId === l.warehouseId)?.quantity ?? 0

  const errors = (l: Line) => ({
    item: !l.itemId ? 'Elija un artículo' : null,
    warehouse: !l.warehouseId ? 'Elija el almacén' : null,
    to: isTransfer && (!l.toWarehouseId || l.toWarehouseId === l.warehouseId) ? 'Elija otro almacén' : null,
    quantity: !(Number(l.quantity) > 0) ? 'Mayor que cero' : null,
    cost: needsCost && (l.unitCost === '' || Number(l.unitCost) < 0) ? 'Indique el costo' : null,
  })
  const invalid = !day || (isAdjustment && !reason.trim()) || lines.some((l) => Object.values(errors(l)).some(Boolean))

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    if (invalid) return
    void run(async () => {
      const saved = await api.request<MovementDto>('/api/inventory/movements', { method: 'POST', body: { kind, date: day, reason: reason.trim() || null, reference: null, lines: lines.map((l) => ({
        itemId: l.itemId, warehouseId: l.warehouseId, quantity: Number(l.quantity), unitCost: needsCost ? Number(l.unitCost) : null, toWarehouseId: isTransfer ? l.toWarehouseId : null })) } })
      navigate(`/inventario/movimientos/${saved.id}`)
    }, 'Movimiento registrado.')
  }

  const loadError = items.err ?? warehouses.err
  return (
    <form onSubmit={submit} noValidate>
      <Stack>
        <PageHeader title="Nuevo movimiento" back={{ to: '/inventario/movimientos', label: 'Movimientos' }} />
        {loadError && <Alert color="red">{loadError}</Alert>}
        <Card>
          <SimpleGrid cols={{ base: 1, sm: 3 }}>
            <Select label="Tipo" value={kind} allowDeselect={false} onChange={(v) => v && setKind(v)} data={MOVEMENT_KINDS.filter(([v]) => v !== 'reversal').map(([value, label]) => ({ value, label }))} />
            <DateInput label="Fecha" required value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" error={tried && !day ? 'Indique la fecha' : null} />
            <TextInput label="Motivo" required={isAdjustment} value={reason} onChange={(e) => setReason(e.currentTarget.value)} maxLength={200}
              error={tried && isAdjustment && !reason.trim() ? 'Los ajustes necesitan un motivo' : null} />
          </SimpleGrid>
        </Card>
        <Card>
          <Table.ScrollContainer minWidth={isTransfer || needsCost ? 760 : 620}>
            <Table highlightOnHover={false}>
              <Table.Thead><Table.Tr>
                <Table.Th miw={240}>Artículo</Table.Th><Table.Th w={150}>{isTransfer ? 'Origen' : 'Almacén'}</Table.Th>{isTransfer && <Table.Th w={150}>Destino</Table.Th>}
                <Table.Th w={140}>Cantidad</Table.Th>{needsCost && <Table.Th w={150}>Costo unitario</Table.Th>}<Table.Th w={40} />
              </Table.Tr></Table.Thead>
              <Table.Tbody>{lines.map((l, n) => {
                const e = tried ? errors(l) : null
                return <Table.Tr key={l.key} style={{ verticalAlign: 'top' }}>
                  <Table.Td><RecordSelect aria-label={`Artículo, línea ${n + 1}`} placeholder="Buscar artículo…" path="/api/masterdata/items?kind=inventory&active=true" records={items} format={itemLabel} value={l.itemId || null} error={e?.item}
                    onChange={(v) => set(l.key, { itemId: v ?? '' })} /></Table.Td>
                  <Table.Td><Select aria-label={`${isTransfer ? 'Origen' : 'Almacén'}, línea ${n + 1}`} value={l.warehouseId || null} error={e?.warehouse} data={activeWarehouses} onChange={(v) => set(l.key, { warehouseId: v ?? '' })} /></Table.Td>
                  {isTransfer && <Table.Td><Select aria-label={`Destino, línea ${n + 1}`} value={l.toWarehouseId || null} error={e?.to} data={activeWarehouses.filter((w) => w.value !== l.warehouseId)} onChange={(v) => set(l.key, { toWarehouseId: v ?? '' })} /></Table.Td>}
                  <Table.Td>
                    <NumberInput aria-label={`Cantidad, línea ${n + 1}`} value={l.quantity} onChange={(v) => set(l.key, { quantity: v })} min={0} decimalScale={4} hideControls error={e?.quantity} />
                    {!needsCost && l.itemId && l.warehouseId && <Text size="xs" c={Number(l.quantity) > available(l) ? 'red' : 'dimmed'}>Disponible: {quantity(available(l))}</Text>}
                  </Table.Td>
                  {needsCost && <Table.Td><NumberInput aria-label={`Costo, línea ${n + 1}`} value={l.unitCost} onChange={(v) => set(l.key, { unitCost: v })} min={0} decimalScale={6} thousandSeparator="," hideControls error={e?.cost} /></Table.Td>}
                  <Table.Td><ActionIcon variant="subtle" color="red" mt={6} disabled={lines.length === 1} aria-label={`Quitar línea ${n + 1}`} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><IconTrash size={16} /></ActionIcon></Table.Td>
                </Table.Tr>
              })}</Table.Tbody>
            </Table>
          </Table.ScrollContainer>
          <Group justify="space-between" mt="md">
            <Button variant="light" leftSection={<IconPlus size={16} />} onClick={() => setLines([...lines, blank()])}>Agregar línea</Button>
            {!needsCost && <Text size="xs" c="dimmed">Las salidas y traslados se valoran automáticamente al costo promedio.</Text>}
          </Group>
        </Card>
        <Group justify="flex-end">
          <Button variant="default" component={Link} to="/inventario/movimientos">Cancelar</Button>
          <Button type="submit" loading={busy}>Registrar movimiento</Button>
        </Group>
      </Stack>
    </form>
  )
}
