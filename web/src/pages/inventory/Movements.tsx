import { useMemo, useState } from 'react'
import { Alert, Anchor, Badge, Button, Card, Select, Stack } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { Link, useNavigate } from 'react-router'
import { InvPerms, MOVEMENT_KINDS, type MovementSummary } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { useFetch } from '../../ui/hooks'
import { date } from '../../ui/format'
import { kindName } from './labels'

const NONE: never[] = []
const columns: Column<MovementSummary>[] = [
  { key: 'number', header: 'Número', nowrap: true, value: (m) => m.number, render: (m) => <Anchor component={Link} to={`/inventario/movimientos/${m.id}`} size="sm" onClick={(e) => e.stopPropagation()}>{m.number}</Anchor> },
  { key: 'date', header: 'Fecha', nowrap: true, value: (m) => m.date, render: (m) => date(m.date) },
  { key: 'kind', header: 'Tipo', value: (m) => kindName(m.kind) },
  { key: 'reason', header: 'Motivo', value: (m) => m.reason ?? '' },
  { key: 'status', header: 'Estado', value: (m) => (m.isReversed ? 'Revertido' : ''), render: (m) => m.isReversed && <Badge color="gray" variant="light">Revertido</Badge> },
]

export default function Movements() {
  const { can } = useSession()
  const navigate = useNavigate()
  const list = useFetch<MovementSummary[]>('/api/inventory/movements?take=200')
  const [kind, setKind] = useState<string | null>(null)
  const rows = useMemo(() => (list.data ?? NONE).filter((m: MovementSummary) => !kind || m.kind === kind), [list.data, kind])

  return (
    <Stack>
      <PageHeader title="Movimientos de inventario">
        {can(InvPerms.Post) && <Button component={Link} to="/inventario/movimientos/nuevo" leftSection={<IconPlus size={16} />}>Nuevo movimiento</Button>}
      </PageHeader>
      {list.err && <Alert color="red">{list.err}</Alert>}
      <Card>
        <DataTable data={rows} columns={columns} rowKey={(m) => m.id} onRowClick={(m) => navigate(`/inventario/movimientos/${m.id}`)} loading={list.loading} empty="Todavía no hay movimientos."
          toolbar={<Select aria-label="Filtrar por tipo" placeholder="Todos los tipos" clearable value={kind} onChange={setKind} data={MOVEMENT_KINDS.map(([value, label]) => ({ value, label }))} />} />
      </Card>
    </Stack>
  )
}
