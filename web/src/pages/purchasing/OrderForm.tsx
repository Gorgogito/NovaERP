import { useState, type FormEvent } from 'react'
import { ActionIcon, Alert, Button, Card, Group, Loader, NumberInput, Select, SimpleGrid, Stack, Table, Text, Textarea } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { Link, useNavigate, useParams } from 'react-router'
import { CURRENCIES, type ItemDto, type PartnerSummary, type PurchaseOrderDto, type SetupStatus, type WarehouseDto } from '../../api/types'
import { todayPe } from '../../dates'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import RecordSelect from '../../ui/RecordSelect'
import { itemLabel, partnerLabel, useRecords } from '../../ui/records'

interface Line { key: number; itemId: string; warehouseId: string; quantity: number | string; unitPrice: number | string; discountPct: number | string }
let nextKey = 0
const blank = (): Line => ({ key: ++nextKey, itemId: '', warehouseId: '', quantity: 1, unitPrice: '', discountPct: 0 })
const round2 = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100

/** Carga la orden (si se edita) antes de montar el formulario, para que arranque con sus valores. */
export default function OrderForm() {
  const { id } = useParams()
  const order = useFetch<PurchaseOrderDto>(id ? `/api/purchasing/orders/${id}` : null)
  if (order.err) return <Alert color="red">{order.err}</Alert>
  if (id && !order.data) return <Loader />
  return <Form key={id ?? 'new'} order={order.data} />
}

function Form({ order }: { order: PurchaseOrderDto | null }) {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const warehouses = useFetch<WarehouseDto[]>('/api/inventory/warehouses')
  const setup = useFetch<SetupStatus>('/api/purchasing/setup')

  const [partnerId, setPartnerId] = useState<string | null>(order?.partnerId ?? null)
  const [day, setDay] = useState<string | null>(order?.issueDate ?? todayPe())
  const [expected, setExpected] = useState<string | null>(order?.expectedDate ?? null)
  const [currency, setCurrency] = useState(order?.currencyCode ?? 'PEN')
  const [notes, setNotes] = useState(order?.notes ?? '')
  const [lines, setLines] = useState<Line[]>(() => order
    ? order.lines.map((l) => ({ ...blank(), itemId: l.itemId, warehouseId: l.warehouseId ?? '', quantity: l.quantity, unitPrice: l.unitPrice, discountPct: l.discountPct }))
    : [blank()])
  const [tried, setTried] = useState(false)

  const suppliers = useRecords<PartnerSummary>('/api/masterdata/partners', [partnerId])
  const items = useRecords<ItemDto>('/api/masterdata/items', lines.map((l) => l.itemId))
  const itemOf = items.get
  const set = (key: number, p: Partial<Line>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...p } : l)))

  // Vista previa: el cálculo oficial lo hace el servidor al guardar. Un proveedor del exterior no factura IGV.
  const abroad = currency !== 'PEN' && !!partnerId && suppliers.get(partnerId)?.docType !== '6'
  const igvRate = Number(setup.data?.items.find((i) => i.key === 'tax.igv_rate')?.currentValue ?? 0)
  const amount = (l: Line) => round2((Number(l.quantity) || 0) * (Number(l.unitPrice) || 0) * (1 - (Number(l.discountPct) || 0) / 100))
  const subtotal = lines.reduce((s, l) => s + amount(l), 0)
  const igv = abroad ? 0 : round2(lines.filter((l) => itemOf(l.itemId)?.taxAffectation === 'taxed').reduce((s, l) => s + amount(l), 0) * igvRate)

  const errors = (l: Line) => ({
    item: !l.itemId ? 'Elija un artículo' : null,
    warehouse: itemOf(l.itemId)?.kind === 'inventory' && !l.warehouseId ? 'Elija el almacén' : null,
    quantity: !(Number(l.quantity) > 0) ? 'Mayor que cero' : null,
    price: !(Number(l.unitPrice) > 0) ? 'Indique el precio' : null,
  })
  const lateExpected = !!expected && !!day && expected < day
  const invalid = !partnerId || !day || lateExpected || lines.some((l) => Object.values(errors(l)).some(Boolean))

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    // Sin los datos del artículo no se sabe si lleva almacén.
    if (invalid || items.loading) return
    void run(async () => {
      const body = { partnerId, issueDate: day, expectedDate: expected, currencyCode: currency, notes: notes.trim() || null, lines: lines.map((l) => ({
        itemId: l.itemId, warehouseId: itemOf(l.itemId)?.kind === 'inventory' ? l.warehouseId : null, quantity: Number(l.quantity),
        unitPrice: Number(l.unitPrice), discountPct: Number(l.discountPct) || 0 })) }
      const saved = await api.request<PurchaseOrderDto>(order ? `/api/purchasing/orders/${order.id}` : '/api/purchasing/orders', { method: order ? 'PUT' : 'POST', body })
      navigate(`/compras/ordenes/${saved.id}`)
    }, order ? 'Cambios guardados.' : 'Orden guardada como borrador.')
  }

  const loadError = suppliers.err ?? items.err ?? warehouses.err
  const back = order ? { to: `/compras/ordenes/${order.id}`, label: order.number } : { to: '/compras', label: 'Compras' }
  return (
    <form onSubmit={submit} noValidate>
      <Stack>
        <PageHeader title={order ? `Editar ${order.number}` : 'Nueva orden de compra'} back={back} />
        {loadError && <Alert color="red">{loadError}</Alert>}
        <Card>
          <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
            <RecordSelect label="Proveedor" placeholder="Buscar proveedor…" required path="/api/masterdata/partners?role=supplier&active=true" records={suppliers} format={partnerLabel} value={partnerId} onChange={setPartnerId}
              error={tried && !partnerId ? 'Elija el proveedor' : null} />
            <DateInput label="Fecha" required value={day} onChange={setDay} maxDate={todayPe()} valueFormat="DD/MM/YYYY" error={tried && !day ? 'Indique la fecha' : null} />
            <DateInput label="Entrega esperada" clearable value={expected} onChange={setExpected} valueFormat="DD/MM/YYYY" error={lateExpected ? 'No puede ser anterior a la orden' : null} />
            <Select label="Moneda" value={currency} allowDeselect={false} data={Object.entries(CURRENCIES).map(([value, label]) => ({ value, label }))} onChange={(v) => v && setCurrency(v)} />
          </SimpleGrid>
          {abroad && <Text size="sm" c="dimmed" mt="sm">Proveedor del exterior: la orden no lleva IGV; el de la mercadería se paga en aduana con la DAM.</Text>}
        </Card>
        <Card>
          <Table.ScrollContainer minWidth={820} className="lines-wrap">
            <Table highlightOnHover={false} verticalSpacing="xs" className="lines-stack">
              <Table.Thead><Table.Tr>
                <Table.Th miw={240}>Artículo</Table.Th><Table.Th w={140}>Almacén</Table.Th><Table.Th w={110}>Cantidad</Table.Th>
                <Table.Th w={140}>Precio sin IGV</Table.Th><Table.Th w={100}>Desc. %</Table.Th><Table.Th w={130} className="num">Importe</Table.Th><Table.Th w={40} />
              </Table.Tr></Table.Thead>
              <Table.Tbody>
                {lines.map((l, n) => {
                  const e = tried ? errors(l) : null
                  return <Table.Tr key={l.key} style={{ verticalAlign: 'top' }}>
                    <Table.Td data-label="Artículo"><RecordSelect aria-label={`Artículo, línea ${n + 1}`} placeholder="Buscar artículo…" path="/api/masterdata/items?active=true&use=purchase" records={items} format={itemLabel} value={l.itemId || null} error={e?.item}
                      onChange={(v) => set(l.key, { itemId: v ?? '' })} /></Table.Td>
                    <Table.Td data-label="Almacén">{itemOf(l.itemId)?.kind === 'inventory'
                      ? <Select aria-label={`Almacén, línea ${n + 1}`} value={l.warehouseId || null} error={e?.warehouse} onChange={(v) => set(l.key, { warehouseId: v ?? '' })}
                          data={(warehouses.data ?? []).filter((w) => w.isActive).map((w) => ({ value: w.id, label: w.code }))} />
                      : <Text size="sm" c="dimmed" pt={8}>—</Text>}</Table.Td>
                    <Table.Td data-label="Cantidad"><NumberInput aria-label={`Cantidad, línea ${n + 1}`} value={l.quantity} onChange={(v) => set(l.key, { quantity: v })} min={0} decimalScale={4} hideControls error={e?.quantity} /></Table.Td>
                    <Table.Td data-label="Precio sin IGV"><NumberInput aria-label={`Precio, línea ${n + 1}`} value={l.unitPrice} onChange={(v) => set(l.key, { unitPrice: v })} min={0} decimalScale={4} thousandSeparator="," hideControls error={e?.price} /></Table.Td>
                    <Table.Td data-label="Descuento %"><NumberInput aria-label={`Descuento, línea ${n + 1}`} value={l.discountPct} onChange={(v) => set(l.key, { discountPct: v })} min={0} max={100} decimalScale={2} hideControls /></Table.Td>
                    <Table.Td data-label="Importe" className="num"><Text size="sm" pt={8}>{money(amount(l), currency)}</Text></Table.Td>
                    <Table.Td><ActionIcon variant="subtle" color="red" mt={6} disabled={lines.length === 1} onClick={() => setLines(lines.filter((x) => x.key !== l.key))} aria-label={`Quitar línea ${n + 1}`}><IconTrash size={16} /></ActionIcon></Table.Td>
                  </Table.Tr>
                })}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
          <Group justify="space-between" align="flex-start" mt="md">
            <Button variant="light" leftSection={<IconPlus size={16} />} onClick={() => setLines([...lines, blank()])}>Agregar línea</Button>
            <Stack gap={2} align="flex-end">
              <Text size="sm">Subtotal {money(subtotal, currency)}</Text>
              <Text size="sm">IGV {money(igv, currency)}</Text>
              <Text size="xl" fw={700}>Total {money(subtotal + igv, currency)}</Text>
              <Text size="xs" c="dimmed">Vista previa: el servidor calcula el importe definitivo.</Text>
            </Stack>
          </Group>
        </Card>
        <Card><Textarea label="Notas" placeholder="Opcional" value={notes} onChange={(e) => setNotes(e.currentTarget.value)} autosize minRows={2} maxLength={1000} /></Card>
        <Group justify="flex-end">
          <Button variant="default" component={Link} to={back.to}>Cancelar</Button>
          <Button type="submit" loading={busy || items.loading}>{order ? 'Guardar cambios' : 'Guardar borrador'}</Button>
        </Group>
      </Stack>
    </form>
  )
}
