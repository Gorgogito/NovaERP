import { useState, type FormEvent } from 'react'
import { Alert, Button, Card, Checkbox, Group, Loader, NumberInput, Select, SimpleGrid, Stack, Switch, Text, TextInput } from '@mantine/core'
import { Link, useNavigate, useParams } from 'react-router'
import type { PartnerDto, UdfDefinitionDto } from '../../api/types'
import { docError } from '../../peruDocs'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import CustomFields from './CustomFields'
import { missing, toPayload } from './udf'
import { DOC_TYPES } from './labels'

/** Alta y edición: espera a tener el registro y las definiciones antes de armar el formulario. */
export default function PartnerForm() {
  const { id } = useParams()
  const partner = useFetch<PartnerDto>(id ? `/api/masterdata/partners/${id}` : null)
  const fields = useFetch<UdfDefinitionDto[]>('/api/udf/active/md.partner')
  const err = partner.err ?? fields.err
  if (err) return <Alert color="red">{err}</Alert>
  if (!fields.data || (id && !partner.data)) return <Loader />
  return <Form key={id ?? 'new'} partner={partner.data} defs={fields.data} />
}

function Form({ partner, defs }: { partner: PartnerDto | null; defs: UdfDefinitionDto[] }) {
  const { api } = useSession()
  const navigate = useNavigate()
  const { busy, run } = useAction()
  const [f, setF] = useState({
    isCustomer: partner?.isCustomer ?? true, isSupplier: partner?.isSupplier ?? false, isActive: partner?.isActive ?? true,
    docType: partner?.docType ?? '6', docNumber: partner?.docNumber ?? '', legalName: partner?.legalName ?? '', tradeName: partner?.tradeName ?? '',
    email: partner?.email ?? '', phone: partner?.phone ?? '', address: partner?.address ?? '',
    paymentTermsDays: (partner?.paymentTermsDays ?? 0) as number | string, creditLimit: (partner?.creditLimit ?? 0) as number | string,
    currencyCode: partner?.currencyCode ?? 'PEN',
  })
  const [custom, setCustom] = useState(partner?.udf ?? {})
  const [tried, setTried] = useState(false)
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }))

  const noDoc = f.docType === '0'
  const errors = {
    role: !f.isCustomer && !f.isSupplier ? 'Marque al menos una opción' : null,
    doc: docError(f.docType, noDoc ? '' : f.docNumber),
    name: !f.legalName.trim() ? 'Escriba la razón social o el nombre' : null,
    email: f.email.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(f.email.trim()) ? 'Correo inválido' : null,
  }
  const invalid = tried ? missing(defs, custom) : new Set<string>()
  const orNull = (s: string) => s.trim() || null
  const back = partner ? `/maestros/socios/${partner.id}` : '/maestros/socios'

  const submit = (e: FormEvent) => {
    e.preventDefault(); setTried(true)
    if (Object.values(errors).some(Boolean) || missing(defs, custom).size > 0) return
    const body = {
      ...f, docNumber: noDoc ? null : f.docNumber.trim(), legalName: f.legalName.trim(), tradeName: orNull(f.tradeName), email: orNull(f.email), phone: orNull(f.phone),
      address: orNull(f.address), paymentTermsDays: Number(f.paymentTermsDays), creditLimit: Number(f.creditLimit), udf: toPayload(defs, custom),
    }
    void run(async () => {
      const saved = await api.request<PartnerDto>(partner ? `/api/masterdata/partners/${partner.id}` : '/api/masterdata/partners', { method: partner ? 'PUT' : 'POST', body })
      navigate(`/maestros/socios/${saved.id}`)
    }, partner ? 'Cambios guardados.' : 'Registrado.')
  }

  return (
    <form onSubmit={submit} noValidate>
      <Stack maw={900}>
        <PageHeader title={partner ? `Editar ${partner.code}` : 'Nuevo cliente o proveedor'} back={{ to: back, label: partner ? partner.legalName : 'Clientes y proveedores' }} />
        <Card>
          <Group>
            <Checkbox label="Es cliente" checked={f.isCustomer} onChange={(e) => set({ isCustomer: e.currentTarget.checked })} />
            <Checkbox label="Es proveedor" checked={f.isSupplier} onChange={(e) => set({ isSupplier: e.currentTarget.checked })} />
            {partner && <Switch label="Activo" checked={f.isActive} onChange={(e) => set({ isActive: e.currentTarget.checked })} ml="auto" />}
          </Group>
          {tried && errors.role && <Text size="xs" c="red" mt={4}>{errors.role}</Text>}
          <SimpleGrid cols={{ base: 1, sm: 2 }} mt="md">
            <Select label="Tipo de documento" value={f.docType} data={DOC_TYPES} allowDeselect={false} onChange={(v) => v && set({ docType: v })} />
            <TextInput label="Número de documento" required={!noDoc} disabled={noDoc} value={noDoc ? '' : f.docNumber} maxLength={15}
              onChange={(e) => set({ docNumber: e.currentTarget.value })} error={!noDoc && (tried || f.docNumber.length >= (f.docType === '6' ? 11 : 8)) ? errors.doc : null} />
            <TextInput label="Razón social o nombre" required value={f.legalName} maxLength={250} onChange={(e) => set({ legalName: e.currentTarget.value })} error={tried ? errors.name : null} />
            <TextInput label="Nombre comercial" value={f.tradeName} maxLength={250} onChange={(e) => set({ tradeName: e.currentTarget.value })} />
          </SimpleGrid>
        </Card>
        <Card>
          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            <TextInput label="Correo" type="email" value={f.email} maxLength={200} onChange={(e) => set({ email: e.currentTarget.value })} error={tried ? errors.email : null} />
            <TextInput label="Teléfono" value={f.phone} maxLength={40} onChange={(e) => set({ phone: e.currentTarget.value })} />
          </SimpleGrid>
          <TextInput label="Dirección" value={f.address} maxLength={300} onChange={(e) => set({ address: e.currentTarget.value })} mt="md" />
          <SimpleGrid cols={{ base: 1, sm: 2 }} mt="md">
            <NumberInput label="Días de crédito" description="0 es al contado" value={f.paymentTermsDays} onChange={(v) => set({ paymentTermsDays: v })} min={0} max={365} allowDecimal={false} clampBehavior="strict" />
            <NumberInput label="Límite de crédito" description={f.currencyCode} value={f.creditLimit} onChange={(v) => set({ creditLimit: v })} min={0} decimalScale={2} thousandSeparator="," hideControls />
          </SimpleGrid>
        </Card>
        <CustomFields defs={defs} values={custom} onChange={setCustom} invalid={invalid} />
        <Group justify="flex-end">
          <Button variant="default" component={Link} to={back}>Cancelar</Button>
          <Button type="submit" loading={busy}>Guardar</Button>
        </Group>
      </Stack>
    </form>
  )
}
