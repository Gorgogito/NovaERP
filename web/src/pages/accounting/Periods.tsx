import { Alert, Badge, Button, Card, Group, Stack, Text } from '@mantine/core'
import { modals } from '@mantine/modals'
import { notifications } from '@mantine/notifications'
import { AccPerms, type PeriodDto } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useAction, useFetch } from '../../ui/hooks'
import { money } from '../../ui/format'
import Destinations from './Destinations'

const NONE: never[] = []
const label = (p: PeriodDto) => `${p.year}-${String(p.month).padStart(2, '0')}`

export default function Periods() {
  const { can, api } = useSession()
  const { busy, run } = useAction()
  const periods = useFetch<PeriodDto[]>('/api/accounting/periods')
  const base = (p: PeriodDto) => `/api/accounting/periods/${p.year}/${p.month}`
  const change = (p: PeriodDto) => {
    const closing = p.status === 'open'
    modals.openConfirmModal({
      title: `${closing ? 'Cerrar' : 'Reabrir'} el periodo ${label(p)}`,
      children: <Text size="sm">{closing ? 'Un periodo cerrado no admite asientos.' : 'El periodo volverá a admitir asientos.'}</Text>,
      labels: { confirm: closing ? 'Cerrar periodo' : 'Reabrir periodo', cancel: 'Cancelar' }, confirmProps: closing ? { color: 'red' } : undefined,
      onConfirm: () => void run(async () => { await api.request(`${base(p)}/${closing ? 'close' : 'reopen'}`, { method: 'POST' }); await periods.reload() }, closing ? 'Periodo cerrado.' : 'Periodo reabierto.'),
    })
  }
  const destinations = (p: PeriodDto) => void run(async () => {
    const r = await api.request<{ number: string; amount: number }>(`${base(p)}/destinations`, { method: 'POST' })
    notifications.show({ color: 'teal', message: `Asiento de destino ${r.number} por ${money(r.amount)}.` })
  })

  const columns: Column<PeriodDto>[] = [
    { key: 'period', header: 'Periodo', value: label, nowrap: true },
    { key: 'status', header: 'Estado', value: (p) => (p.status === 'open' ? 'Abierto' : 'Cerrado'), render: (p) => <Badge color={p.status === 'open' ? 'teal' : 'gray'} variant="light">{p.status === 'open' ? 'Abierto' : 'Cerrado'}</Badge> },
    { key: 'actions', header: '', value: () => '', render: (p) => <Group gap="xs" wrap="nowrap">
      {can(AccPerms.PeriodsManage) && <Button size="compact-sm" variant="default" loading={busy} onClick={() => change(p)}>{p.status === 'open' ? 'Cerrar' : 'Reabrir'}</Button>}
      {p.status === 'open' && can(AccPerms.EntriesPost) && <Button size="compact-sm" variant="default" loading={busy} onClick={() => destinations(p)}>Asiento de destino</Button>}
    </Group> },
  ]
  return (
    <Stack>
      <PageHeader title="Periodos contables" />
      {periods.err && <Alert color="red">{periods.err}</Alert>}
      <Card>
        <DataTable data={periods.data ?? NONE} columns={columns} rowKey={label} loading={periods.loading} empty="Aún no hay periodos: se crean abiertos al registrar el primer asiento." />
        <Text size="xs" c="dimmed" mt="sm">Los periodos se crean abiertos al registrar el primer asiento. Un periodo cerrado no admite asientos.</Text>
      </Card>
      <Destinations />
    </Stack>
  )
}
