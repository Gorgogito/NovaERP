import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Group, Modal, NumberInput, Select, Stack, Tabs, Text, Textarea, TextInput, Title } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { ApprPerms, type RequestDetail, type RequestSummary, type TemplateDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'

const NONE: never[] = []
const STATUS: Record<string, { label: string; color: string }> = {
  pending: { label: 'Pendiente', color: 'yellow' }, approved: { label: 'Aprobada', color: 'teal' }, rejected: { label: 'Rechazada', color: 'red' }, cancelled: { label: 'Cancelada', color: 'gray' },
}
const DOC_TYPES = [{ value: 'sales.order', label: 'Pedido de venta' }, { value: 'purchasing.order', label: 'Orden de compra' }]
const docName = (t: string) => DOC_TYPES.find((d) => d.value === t)?.label ?? t

export default function Approvals() {
  const { can } = useSession()
  const decide = can(ApprPerms.Decide)
  const inbox = useFetch<RequestSummary[]>(decide ? '/api/approvals/inbox' : null)
  const reqs = useFetch<RequestSummary[]>('/api/approvals/requests?take=50')
  const tpls = useFetch<TemplateDto[]>('/api/approvals/templates')
  const [open, setOpen] = useState<string | null>(null)
  const [adding, setAdding] = useState(false)
  const reload = async () => { await Promise.all([inbox.reload(), reqs.reload()]) }
  const { api } = useSession()
  const { busy, run } = useAction()
  const toggle = (t: TemplateDto) => void run(async () => {
    await api.request(`/api/approvals/templates/${t.id}`, { method: 'PUT', body: { documentType: t.documentType, name: t.name, isActive: !t.isActive, amountMin: t.amountMin, amountMax: t.amountMax, discountMin: t.discountMin, stages: t.stages } }); await tpls.reload()
  }, t.isActive ? 'Plantilla desactivada.' : 'Plantilla activada.')

  const requestColumns = (action: string): Column<RequestSummary>[] => [
    { key: 'doc', header: 'Documento', value: (r) => r.documentNumber, nowrap: true },
    { key: 'status', header: 'Estado', value: (r) => STATUS[r.status]?.label ?? r.status, render: (r) => <Badge variant="light" color={STATUS[r.status]?.color ?? 'gray'}>{STATUS[r.status]?.label ?? r.status}</Badge> },
    { key: 'by', header: 'Solicitó', value: (r) => r.requestedByName ?? '' },
    { key: 'amount', header: 'Monto', value: (r) => r.facts.amount ?? 0, numeric: true, render: (r) => money(r.facts.amount ?? 0) },
    { key: 'actions', header: '', value: () => '', render: (r) => <Button size="compact-sm" variant="default" onClick={() => setOpen(r.id)}>{action}</Button> },
  ]
  const templateColumns: Column<TemplateDto>[] = [
    { key: 'name', header: 'Nombre', value: (t) => t.name, render: (t) => <>{t.name}{!t.isActive && <Badge ml="xs" color="gray" variant="light">Inactiva</Badge>}</> },
    { key: 'doc', header: 'Documento', value: (t) => docName(t.documentType) },
    { key: 'cond', header: 'Condición', value: (t) => [t.amountMin != null && `monto ≥ ${money(t.amountMin)}`, t.amountMax != null && `monto < ${money(t.amountMax)}`, t.discountMin != null && `descuento ≥ ${t.discountMin}%`].filter(Boolean).join(' y ') },
    { key: 'stages', header: 'Etapas', value: (t) => t.stages.map((s) => `${s.stageNo}: ${s.required} de ${s.approvers.join('/')}`).join(' → ') },
    { key: 'actions', header: '', value: () => '', render: (t) => can(ApprPerms.Manage) && <Button size="compact-sm" variant="default" loading={busy} onClick={() => toggle(t)}>{t.isActive ? 'Desactivar' : 'Activar'}</Button> },
  ]

  return (
    <Stack>
      <PageHeader title="Aprobaciones" />
      {(inbox.err ?? reqs.err ?? tpls.err) && <Alert color="red">{inbox.err ?? reqs.err ?? tpls.err}</Alert>}
      <Tabs defaultValue={decide ? 'inbox' : 'requests'} keepMounted={false}>
        <Tabs.List mb="md">
          {decide && <Tabs.Tab value="inbox" rightSection={inbox.data && inbox.data.length > 0 ? <Badge size="sm" circle>{inbox.data.length}</Badge> : null}>Mi bandeja</Tabs.Tab>}
          <Tabs.Tab value="requests">Solicitudes</Tabs.Tab>
          <Tabs.Tab value="templates">Plantillas</Tabs.Tab>
        </Tabs.List>
        {decide && <Tabs.Panel value="inbox"><Card><DataTable data={inbox.data ?? NONE} columns={requestColumns('Revisar')} rowKey={(r) => r.id} loading={inbox.loading} empty="No tiene solicitudes por decidir." /></Card></Tabs.Panel>}
        <Tabs.Panel value="requests"><Card><DataTable data={reqs.data ?? NONE} columns={requestColumns('Ver')} rowKey={(r) => r.id} loading={reqs.loading} empty="Aún no hay solicitudes." /></Card></Tabs.Panel>
        <Tabs.Panel value="templates"><Card><Stack>
          {can(ApprPerms.Manage) && <Group justify="flex-end"><Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva plantilla</Button></Group>}
          <DataTable data={tpls.data ?? NONE} columns={templateColumns} rowKey={(t) => t.id} loading={tpls.loading} empty="Aún no hay plantillas: ningún documento pide aprobación." />
        </Stack></Card></Tabs.Panel>
      </Tabs>
      {open && <RequestModal id={open} onClose={() => setOpen(null)} onDecided={reload} />}
      {adding && <NewTemplate onClose={() => setAdding(false)} onSaved={tpls.reload} />}
    </Stack>
  )
}

function RequestModal({ id, onClose, onDecided }: { id: string; onClose: () => void; onDecided: () => Promise<void> }) {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const detail = useFetch<RequestDetail>(`/api/approvals/requests/${id}`)
  const [comment, setComment] = useState('')
  const [tried, setTried] = useState(false)
  const d = detail.data
  const decide = (decision: 'approve' | 'reject') => {
    if (decision === 'reject' && !comment.trim()) { setTried(true); return }
    void run(async () => { await api.request(`/api/approvals/requests/${id}/decide`, { method: 'POST', body: { decision, comment: comment.trim() || null } }); onClose(); await onDecided() },
      decision === 'approve' ? 'Solicitud aprobada.' : 'Solicitud rechazada.')
  }
  return (
    <Modal opened onClose={onClose} size="lg" title={d ? `${d.summary.documentNumber} · ${STATUS[d.summary.status]?.label ?? d.summary.status}` : 'Solicitud'}>
      {detail.err && <Alert color="red">{detail.err}</Alert>}
      {d && <Stack>
        {d.stages.map((s) => <Card key={s.seq} withBorder padding="sm">
          <Text fw={600}>Etapa {s.seq} <Text span c="dimmed" fw={400}>({s.templateName})</Text></Text>
          <Text size="sm">{s.approvals}/{s.required} aprobaciones · {s.status} · aprobadores: {s.approvers.join(', ')}</Text>
          {s.decisions.map((x, i) => <Text key={i} size="sm" ml="md">{x.username}: {x.decision === 'approve' ? 'aprobó' : 'rechazó'}{x.comment ? ` — ${x.comment}` : ''}</Text>)}
        </Card>)}
        {d.summary.status === 'pending' && can(ApprPerms.Decide) && <>
          <Textarea label="Comentario" description="Obligatorio al rechazar" value={comment} onChange={(e) => setComment(e.currentTarget.value)} rows={2} error={tried && !comment.trim() ? 'Indique el motivo del rechazo' : null} />
          <Group justify="flex-end">
            <Button color="red" variant="light" loading={busy} onClick={() => decide('reject')}>Rechazar</Button>
            <Button loading={busy} onClick={() => decide('approve')}>Aprobar</Button>
          </Group>
        </>}
      </Stack>}
    </Modal>
  )
}

const num = (v: number | string) => (v === '' ? null : Number(v))

function NewTemplate({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ name: '', documentType: 'sales.order', approvers: '' })
  const [amountMin, setAmountMin] = useState<number | string>('')
  const [amountMax, setAmountMax] = useState<number | string>('')
  const [discountMin, setDiscountMin] = useState<number | string>('')
  const [required, setRequired] = useState<number | string>(1)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/approvals/templates', { method: 'POST', body: { documentType: f.documentType, name: f.name, isActive: true, amountMin: num(amountMin), amountMax: num(amountMax), discountMin: num(discountMin),
      stages: [{ stageNo: 1, approvers: f.approvers.split(',').map((s) => s.trim()).filter(Boolean), required: Number(required) }] } })
    onClose(); await onSaved()
  }, 'Plantilla creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva plantilla (una etapa)">
      <form onSubmit={submit}><Stack>
        <TextInput label="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.currentTarget.value })} required data-autofocus />
        <Select label="Documento" value={f.documentType} allowDeselect={false} data={DOC_TYPES} onChange={(v) => v && setF({ ...f, documentType: v })} />
        <Title order={6}>Se pide aprobación cuando…</Title>
        <Group grow>
          <NumberInput label="Monto mínimo" value={amountMin} onChange={setAmountMin} min={0} decimalScale={2} thousandSeparator="," hideControls />
          <NumberInput label="Monto máximo" value={amountMax} onChange={setAmountMax} min={0} decimalScale={2} thousandSeparator="," hideControls />
          <NumberInput label="Descuento mín." value={discountMin} onChange={setDiscountMin} min={0} max={100} decimalScale={2} suffix=" %" hideControls />
        </Group>
        <TextInput label="Aprobadores" description="Separados por coma: role:gerente, user:<id>" value={f.approvers} onChange={(e) => setF({ ...f, approvers: e.currentTarget.value })} required />
        <NumberInput label="Aprobaciones requeridas" value={required} onChange={setRequired} min={1} allowDecimal={false} />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear plantilla</Button></Group>
      </Stack></form>
    </Modal>
  )
}
