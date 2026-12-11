import { useState, type FormEvent } from 'react'
import { Alert, Badge, Button, Card, Checkbox, Group, Menu, Modal, NumberInput, ScrollArea, Select, SimpleGrid, Stack, Text, TextInput, Title, UnstyledButton } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconChevronDown, IconPlus } from '@tabler/icons-react'
import { CrmPerms, type OpportunityDto, type OpportunitySummary, type PipelineRow, type StageDto } from '../../api/types'
import { useSession } from '../../session'
import PageHeader from '../../ui/PageHeader'
import ReasonModal from '../../ui/ReasonModal'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'

const ACTIVITY_KINDS = [{ value: 'call', label: 'Llamada' }, { value: 'meeting', label: 'Reunión' }, { value: 'email', label: 'Correo' }, { value: 'task', label: 'Tarea' }]

export default function Crm() {
  const { can } = useSession()
  const manage = can(CrmPerms.Manage)
  const opps = useFetch<OpportunitySummary[]>('/api/crm/opportunities?take=200')
  const stages = useFetch<StageDto[]>('/api/crm/stages')
  const pipe = useFetch<PipelineRow[]>('/api/crm/pipeline')
  const [open, setOpen] = useState<string | null>(null)
  const [adding, setAdding] = useState(false)
  const reload = async () => { await Promise.all([opps.reload(), pipe.reload()]) }
  const active = (pipe.data ?? []).filter((r) => !['won', 'lost'].includes(r.stageCode))
  const sum = (k: 'count' | 'amount' | 'weighted') => active.reduce((s, r) => s + r[k], 0)

  return (
    <Stack>
      <PageHeader title="CRM · Embudo de ventas">{manage && <Button leftSection={<IconPlus size={16} />} onClick={() => setAdding(true)}>Nueva oportunidad</Button>}</PageHeader>
      {(opps.err ?? stages.err ?? pipe.err) && <Alert color="red">{opps.err ?? stages.err ?? pipe.err}</Alert>}
      <SimpleGrid cols={{ base: 1, sm: 3 }}>
        <Card><Text size="xs" c="dimmed">Oportunidades abiertas</Text><Text fz="xl" fw={600}>{sum('count')}</Text></Card>
        <Card><Text size="xs" c="dimmed">Monto</Text><Text fz="xl" fw={600}>{money(sum('amount'))}</Text></Card>
        <Card><Text size="xs" c="dimmed">Ponderado por probabilidad</Text><Text fz="xl" fw={600}>{money(sum('weighted'))}</Text></Card>
      </SimpleGrid>
      <ScrollArea type="auto" offsetScrollbars>
        <Group align="flex-start" wrap="nowrap" gap="sm">
          {(stages.data ?? []).map((s) => {
            const row = pipe.data?.find((r) => r.stageCode === s.code)
            return <Card key={s.code} w={250} miw={250} padding="sm" bg="var(--mantine-color-default-hover)">
              <Stack gap="xs">
                <div><Text fw={600}>{s.name} <Text span c="dimmed" size="xs" fw={400}>({s.probability}%)</Text></Text>
                  <Text size="xs" c="dimmed">{row?.count ?? 0} · {money(row?.amount ?? 0)}</Text></div>
                {(opps.data ?? []).filter((o) => o.stageCode === s.code).map((o) => <UnstyledButton key={o.id} onClick={() => setOpen(o.id)}>
                  <Card withBorder padding="xs"><Text size="sm" fw={500}>{o.title}</Text><Text size="xs" c="dimmed">{o.displayName} · {money(o.amount, o.currencyCode)}</Text></Card>
                </UnstyledButton>)}
              </Stack>
            </Card>
          })}
        </Group>
      </ScrollArea>
      {open && <OpportunityModal id={open} stages={stages.data ?? []} onClose={() => setOpen(null)} onChanged={reload} />}
      {adding && <NewOpportunity onClose={() => setAdding(false)} onSaved={reload} />}
    </Stack>
  )
}

function OpportunityModal({ id, stages, onClose, onChanged }: { id: string; stages: StageDto[]; onClose: () => void; onChanged: () => Promise<void> }) {
  const { api, can } = useSession()
  const { busy, run } = useAction()
  const manage = can(CrmPerms.Manage)
  const detail = useFetch<OpportunityDto>(`/api/crm/opportunities/${id}`)
  const [losing, setLosing] = useState(false)
  const [act, setAct] = useState({ kind: 'call', subject: '' })
  const o = detail.data

  const move = (stageCode: string, lostReason: string | null = null) => run(async () => {
    await api.request(`/api/crm/opportunities/${id}/stage`, { method: 'POST', body: { stageCode, lostReason } }); await Promise.all([detail.reload(), onChanged()])
  }, 'Etapa actualizada.')
  const addActivity = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request(`/api/crm/opportunities/${id}/activities`, { method: 'POST', body: { kind: act.kind, subject: act.subject, dueAt: null, notes: null } }); setAct({ kind: 'call', subject: '' }); await detail.reload()
  }, 'Actividad agregada.') }
  const done = (aid: string) => void run(async () => { await api.request(`/api/crm/opportunities/${id}/activities/${aid}/done`, { method: 'POST' }); await detail.reload() })

  return (
    <Modal opened onClose={onClose} size="lg" title={o ? `${o.number} · ${o.title}` : 'Oportunidad'}>
      {detail.err && <Alert color="red">{detail.err}</Alert>}
      {o && <Stack>
        <Group justify="space-between">
          <Text>{o.displayName} · {money(o.amount, o.currencyCode)}</Text>
          <Group gap="xs"><Badge>{o.stageName}</Badge>{o.lostReason && <Text size="sm" c="dimmed">({o.lostReason})</Text>}</Group>
        </Group>
        {manage && <Menu>
          <Menu.Target><Button variant="default" rightSection={<IconChevronDown size={14} />} loading={busy}>Mover a otra etapa</Button></Menu.Target>
          <Menu.Dropdown>{stages.filter((s) => s.code !== o.stageCode).map((s) => <Menu.Item key={s.code} onClick={() => (s.code === 'lost' ? setLosing(true) : void move(s.code))}>{s.name}</Menu.Item>)}</Menu.Dropdown>
        </Menu>}
        <Title order={5}>Actividades</Title>
        {o.activities.length === 0 && <Text size="sm" c="dimmed">Sin actividades.</Text>}
        {o.activities.map((a) => <Group key={a.id} justify="space-between" wrap="nowrap">
          <Checkbox readOnly checked={!!a.doneAt} label={`[${ACTIVITY_KINDS.find((k) => k.value === a.kind)?.label ?? a.kind}] ${a.subject}`} />
          {manage && !a.doneAt && <Button size="compact-xs" variant="default" onClick={() => done(a.id)}>Hecha</Button>}
        </Group>)}
        {manage && <form onSubmit={addActivity}><Group align="flex-end" wrap="nowrap">
          <Select aria-label="Tipo de actividad" data={ACTIVITY_KINDS} value={act.kind} allowDeselect={false} onChange={(v) => v && setAct({ ...act, kind: v })} w={130} />
          <TextInput aria-label="Asunto" placeholder="Asunto" value={act.subject} onChange={(e) => setAct({ ...act, subject: e.currentTarget.value })} required style={{ flex: 1 }} />
          <Button type="submit" loading={busy}>Agregar</Button>
        </Group></form>}
        <Title order={5}>Historial</Title>
        {o.history.map((h, i) => <Text key={i} size="sm">{new Date(h.at).toLocaleString('es-PE')} · {h.fromStage ?? '—'} → {h.toStage}{h.username && ` (${h.username})`}</Text>)}
      </Stack>}
      {losing && <ReasonModal title="Motivo de pérdida" busy={busy} onClose={() => setLosing(false)} onConfirm={(reason) => move('lost', reason)} />}
    </Modal>
  )
}

function NewOpportunity({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const { api } = useSession()
  const { busy, run } = useAction()
  const [f, setF] = useState({ title: '', prospectName: '' })
  const [amount, setAmount] = useState<number | string>('')
  const [close, setClose] = useState<string | null>(null)
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    await api.request('/api/crm/opportunities', { method: 'POST', body: { title: f.title, partnerId: null, prospectName: f.prospectName, contactName: null, contactEmail: null, contactPhone: null, amount: Number(amount || 0), currencyCode: 'PEN', expectedClose: close, ownerUserId: null, source: null, notes: null } })
    onClose(); await onSaved()
  }, 'Oportunidad creada.') }
  return (
    <Modal opened onClose={onClose} title="Nueva oportunidad">
      <form onSubmit={submit}><Stack>
        <TextInput label="Título" value={f.title} onChange={(e) => setF({ ...f, title: e.currentTarget.value })} required data-autofocus />
        <TextInput label="Prospecto" value={f.prospectName} onChange={(e) => setF({ ...f, prospectName: e.currentTarget.value })} required />
        <NumberInput label="Monto (S/)" value={amount} onChange={setAmount} min={0} decimalScale={2} thousandSeparator="," hideControls />
        <DateInput label="Cierre esperado" value={close} onChange={setClose} clearable valueFormat="DD/MM/YYYY" />
        <Group justify="flex-end"><Button variant="default" onClick={onClose}>Cancelar</Button><Button type="submit" loading={busy}>Crear</Button></Group>
      </Stack></form>
    </Modal>
  )
}
