import { useState, type FormEvent } from 'react'
import { ActionIcon, Alert, Badge, Button, Card, Group, Loader, Modal, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { modals } from '@mantine/modals'
import { IconEdit, IconPlus, IconTrash } from '@tabler/icons-react'
import { Link, useParams } from 'react-router'
import { MdPerms, type ContactDto, type PartnerDto, type UdfDefinitionDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import { display } from './udf'
import { docTypeName } from './labels'

const Data = ({ label, value }: { label: string; value: string | null }) => <div><Text size="xs" c="dimmed">{label}</Text><Text>{value || '—'}</Text></div>

export default function PartnerView() {
  const { id } = useParams()
  const { can, api } = useSession()
  const { run } = useAction()
  const partner = useFetch<PartnerDto>(`/api/masterdata/partners/${id}`)
  const fields = useFetch<UdfDefinitionDto[]>('/api/udf/active/md.partner')
  const [adding, setAdding] = useState(false)
  const p = partner.data
  if (partner.err) return <Alert color="red">{partner.err}</Alert>
  if (!p) return <Loader />
  const manage = can(MdPerms.PartnersManage)

  const remove = (c: ContactDto) => modals.openConfirmModal({
    title: 'Quitar contacto', children: <Text size="sm">Se quitará a {c.name} de los contactos de {p.legalName}.</Text>, confirmProps: { color: 'red' },
    onConfirm: () => void run(async () => { await api.request(`/api/masterdata/partners/${p.id}/contacts/${c.id}`, { method: 'DELETE' }); await partner.reload() }, 'Contacto quitado.'),
  })

  return (
    <Stack maw={900}>
      <PageHeader title={p.legalName} back={{ to: '/maestros/socios', label: 'Clientes y proveedores' }}
        badges={<>{p.isCustomer && <Badge variant="light">Cliente</Badge>}{p.isSupplier && <Badge variant="light" color="grape">Proveedor</Badge>}{!p.isActive && <Badge color="gray" variant="light">Inactivo</Badge>}</>}>
        {manage && <Button component={Link} to={`/maestros/socios/${p.id}/editar`} leftSection={<IconEdit size={16} />}>Editar</Button>}
      </PageHeader>
      <Card>
        <SimpleGrid cols={{ base: 1, sm: 3 }}>
          <Data label="Código" value={p.code} />
          <Data label={docTypeName(p.docType)} value={p.docNumber} />
          <Data label="Nombre comercial" value={p.tradeName} />
          <Data label="Correo" value={p.email} />
          <Data label="Teléfono" value={p.phone} />
          <Data label="Dirección" value={p.address} />
          <Data label="Condición de pago" value={p.paymentTermsDays === 0 ? 'Al contado' : `${p.paymentTermsDays} días`} />
          <Data label="Límite de crédito" value={money(p.creditLimit, p.currencyCode)} />
          {(fields.data ?? []).map((d) => <Data key={d.key} label={d.label} value={display(d, p.udf?.[d.key])} />)}
        </SimpleGrid>
      </Card>
      <Card>
        <Group justify="space-between" mb="sm">
          <Title order={4}>Contactos</Title>
          {manage && <Button variant="light" leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nuevo contacto</Button>}
        </Group>
        {p.contacts.length === 0 ? <Text c="dimmed" ta="center" py="md">Sin contactos.</Text> : <Table.ScrollContainer minWidth={560}><Table>
          <Table.Thead><Table.Tr><Table.Th>Nombre</Table.Th><Table.Th>Cargo</Table.Th><Table.Th>Correo</Table.Th><Table.Th>Teléfono</Table.Th><Table.Th /></Table.Tr></Table.Thead>
          <Table.Tbody>{p.contacts.map((c) => <Table.Tr key={c.id}>
            <Table.Td>{c.name}</Table.Td><Table.Td>{c.role}</Table.Td><Table.Td>{c.email}</Table.Td><Table.Td>{c.phone}</Table.Td>
            <Table.Td>{manage && <ActionIcon variant="subtle" color="red" aria-label={`Quitar a ${c.name}`} onClick={() => remove(c)}><IconTrash size={16} /></ActionIcon>}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>}
      </Card>
      {adding && <NewContact partnerId={p.id} onClose={() => setAdding(false)} onSaved={partner.reload} />}
    </Stack>
  )
}

function NewContact({ partnerId, onClose, onSaved }: { partnerId: string; onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [c, setC] = useState({ name: '', role: '', email: '', phone: '' })
  const orNull = (s: string) => s.trim() || null
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/masterdata/partners/${partnerId}/contacts`, { method: 'POST', body: { name: c.name.trim(), role: orNull(c.role), email: orNull(c.email), phone: orNull(c.phone) } })
    onClose(); await onSaved()
  }, 'Contacto agregado.') }
  return (
    <Modal opened onClose={onClose} title="Nuevo contacto">
      <form onSubmit={submit}><Stack>
        <TextInput label="Nombre" required maxLength={200} value={c.name} onChange={(e) => setC({ ...c, name: e.currentTarget.value })} data-autofocus />
        <TextInput label="Cargo" maxLength={100} value={c.role} onChange={(e) => setC({ ...c, role: e.currentTarget.value })} />
        <TextInput label="Correo" type="email" maxLength={200} value={c.email} onChange={(e) => setC({ ...c, email: e.currentTarget.value })} />
        <TextInput label="Teléfono" maxLength={40} value={c.phone} onChange={(e) => setC({ ...c, phone: e.currentTarget.value })} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Agregar</Button></Group>
      </Stack></form>
    </Modal>
  )
}
