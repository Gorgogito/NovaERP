import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Checkbox, Group, Loader, NumberInput, Select, SimpleGrid, Stack, Switch, Text, TextInput } from '@mantine/core'
import { Link, useNavigate, useParams } from 'react-router'
import type { ItemDto, UdfDefinitionDto, UomDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import CustomFields from './CustomFields'
import { missing, toPayload } from './udf'
import { EXISTENCE_TYPES, ITEM_KINDS, TAX } from './labels'

export default function ItemForm() {
  const { id } = useParams()
  const item = useFetch<ItemDto>(id ? `/api/masterdata/items/${id}` : null)
  const uoms = useFetch<UomDto[]>('/api/masterdata/uoms')
  const fields = useFetch<UdfDefinitionDto[]>('/api/udf/active/md.item')
  const err = item.err ?? uoms.err ?? fields.err
  if (err) return <Alert color="red">{err}</Alert>
  if (!uoms.data || !fields.data || (id && !item.data)) return <Loader />
  return <Form key={id ?? 'new'} item={item.data} uoms={uoms.data} defs={fields.data} />
}

function Form({ item, uoms, defs }: { item: ItemDto | null; uoms: UomDto[]; defs: UdfDefinitionDto[] }) {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const [f, setF] = useState({
    code: item?.code ?? '', name: item?.name ?? '', kind: item?.kind ?? 'inventory', uomCode: item?.uomCode ?? 'NIU', isSold: item?.isSold ?? true, isPurchased: item?.isPurchased ?? true,
    taxAffectation: item?.taxAffectation ?? 'taxed', listPrice: (item?.listPrice ?? 0) as number | string, currencyCode: item?.currencyCode ?? 'PEN', isActive: item?.isActive ?? true,
    existenceType: item?.existenceType ?? '01',
  })
  const [custom, setCustom] = useState(item?.udf ?? {})
  const [tried, setTried] = useState(false)
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }))

  const errors = {
    code: !/^[A-Z0-9][A-Z0-9._-]{0,29}$/.test(f.code) ? 'Letras, números, punto o guion (hasta 30)' : null,
    name: !f.name.trim() ? 'Escriba el nombre' : null,
    use: !f.isSold && !f.isPurchased ? 'Debe poder venderse o comprarse' : null,
  }
  const invalid = tried ? missing(defs, custom) : new Set<string>()

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    if (Object.values(errors).some(Boolean) || missing(defs, custom).size > 0) return
    const body = { ...f, name: f.name.trim(), listPrice: Number(f.listPrice), udf: toPayload(defs, custom) }
    void run(async () => {
      await api.request(item ? `/api/masterdata/items/${item.id}` : '/api/masterdata/items', { method: item ? 'PUT' : 'POST', body })
      navigate('/maestros/articulos')
    }, item ? 'Cambios guardados.' : 'Artículo creado.')
  }

  return (
    <form onSubmit={submit} noValidate>
      <Stack maw={900}>
        <PageHeader title={item ? `Editar ${item.code}` : 'Nuevo artículo'} back={{ to: '/maestros/articulos', label: 'Artículos' }} />
        <Card>
          {item && <Group justify="flex-end" mb="xs"><Switch label="Activo" checked={f.isActive} onChange={(e) => set({ isActive: e.currentTarget.checked })} /></Group>}
          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            <TextInput label="Código" required disabled={!!item} description={item ? 'El código no se puede cambiar' : undefined} value={f.code} maxLength={30}
              onChange={(e) => set({ code: e.currentTarget.value.toUpperCase() })} error={tried ? errors.code : null} />
            <TextInput label="Nombre" required value={f.name} maxLength={250} onChange={(e) => set({ name: e.currentTarget.value })} error={tried ? errors.name : null} />
            <Select label="Tipo" value={f.kind} data={ITEM_KINDS} allowDeselect={false} onChange={(v) => v && set({ kind: v })} />
            <Select label="Unidad de medida" value={f.uomCode} searchable allowDeselect={false} onChange={(v) => v && set({ uomCode: v })}
              data={uoms.filter((u) => u.isActive || u.code === f.uomCode).map((u) => ({ value: u.code, label: `${u.code} · ${u.name}` }))} />
            <NumberInput label="Precio de lista" description={f.currencyCode} value={f.listPrice} onChange={(v) => set({ listPrice: v })} min={0} decimalScale={4} thousandSeparator="," hideControls />
            <Select label="Afectación del IGV" value={f.taxAffectation} data={TAX} allowDeselect={false} onChange={(v) => v && set({ taxAffectation: v })} />
            {f.kind === 'inventory' && <Select label="Tipo de existencia" value={f.existenceType} data={EXISTENCE_TYPES} allowDeselect={false} onChange={(v) => v && set({ existenceType: v })} />}
          </SimpleGrid>
          <Group mt="md">
            <Checkbox label="Se vende" checked={f.isSold} onChange={(e) => set({ isSold: e.currentTarget.checked })} />
            <Checkbox label="Se compra" checked={f.isPurchased} onChange={(e) => set({ isPurchased: e.currentTarget.checked })} />
          </Group>
          {tried && errors.use && <Text size="xs" c="red" mt={4}>{errors.use}</Text>}
        </Card>
        <CustomFields defs={defs} values={custom} onChange={setCustom} invalid={invalid} />
        <Group justify="flex-end">
          <Button variant="default" component={Link} to="/maestros/articulos">Cancelar</Button>
          <Button type="submit" loading={busy}>Guardar</Button>
        </Group>
      </Stack>
    </form>
  )
}
