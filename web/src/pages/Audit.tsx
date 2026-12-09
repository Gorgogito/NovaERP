import { useEffect, useState } from 'react'
import { useSession } from '../session'
import type { AuditEntry } from '../api/types'

export default function Audit() {
  const { api } = useSession()
  const [rows, setRows] = useState<AuditEntry[]>([])
  const [err, setErr] = useState<string | null>(null)
  const [more, setMore] = useState(true)

  async function load(before?: number) {
    try {
      const page = await api.request<AuditEntry[]>(`/api/audit?take=50${before ? `&before=${before}` : ''}`)
      setRows((r) => (before ? [...r, ...page] : page)); setMore(page.length === 50)
    } catch (e) { setErr(e instanceof Error ? e.message : 'Error') }
  }
  useEffect(() => { void load() }, []) // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <section>
      <h2>Auditoría</h2>
      {err && <p role="alert" style={{ color: '#b00020' }}>{err}</p>}
      <table><thead><tr><th>Fecha</th><th>Usuario</th><th>Acción</th><th>Entidad</th><th>IP</th></tr></thead>
        <tbody>{rows.map((a) => (
          <tr key={a.id}><td>{new Date(a.at).toLocaleString('es-PE')}</td><td>{a.username ?? '—'}</td><td>{a.action}</td><td>{a.entity ?? ''} {a.entityId ?? ''}</td><td>{a.ip ?? ''}</td></tr>
        ))}</tbody></table>
      {more && rows.length > 0 && <button onClick={() => load(rows[rows.length - 1].id)}>Ver más</button>}
    </section>
  )
}
