import { useEffect, useState } from 'react'
import { Alert, Button, Card, Group, Stack } from '@mantine/core'
import type { AuditEntry } from '../../api/types'
import { useSession } from '../../session'
import DataTable, { type Column } from '../../ui/DataTable'
import PageHeader from '../../ui/PageHeader'
import { errorText } from '../../ui/format'

const TAKE = 50

export default function Audit() {
  const { api } = useSession()
  const [rows, setRows] = useState<AuditEntry[]>([])
  const [err, setErr] = useState<string | null>(null)
  const [more, setMore] = useState(true)
  const [loading, setLoading] = useState(true)

  async function load(before?: number) {
    setLoading(true)
    try {
      const page = await api.request<AuditEntry[]>(`/api/audit?take=${TAKE}${before ? `&before=${before}` : ''}`)
      setRows((r) => (before ? [...r, ...page] : page)); setMore(page.length === TAKE); setErr(null)
    } catch (x) { setErr(errorText(x)) } finally { setLoading(false) }
  }
  // eslint-disable-next-line react-hooks/set-state-in-effect
  useEffect(() => { void load() }, []) // eslint-disable-line react-hooks/exhaustive-deps

  const columns: Column<AuditEntry>[] = [
    { key: 'at', header: 'Fecha', value: (a) => a.at, nowrap: true, render: (a) => new Date(a.at).toLocaleString('es-PE') },
    { key: 'user', header: 'Usuario', value: (a) => a.username ?? '—' },
    { key: 'action', header: 'Acción', value: (a) => a.action },
    { key: 'entity', header: 'Entidad', value: (a) => `${a.entity ?? ''} ${a.entityId ?? ''}`.trim() },
    { key: 'ip', header: 'IP', value: (a) => a.ip ?? '' },
  ]
  return (
    <Stack>
      <PageHeader title="Auditoría" />
      {err && <Alert color="red">{err}</Alert>}
      <Card>
        <DataTable data={rows} columns={columns} rowKey={(a) => String(a.id)} loading={loading} pageSize={25} />
        {more && rows.length > 0 && <Group justify="center" mt="sm"><Button variant="default" loading={loading} onClick={() => void load(rows[rows.length - 1].id)}>Cargar registros anteriores</Button></Group>}
      </Card>
    </Stack>
  )
}
