import { useEffect, useState } from 'react'
import { useSession } from '../session'
import type { RoleDto } from '../api/types'

export default function Roles() {
  const { api } = useSession()
  const [roles, setRoles] = useState<RoleDto[]>([])
  const [err, setErr] = useState<string | null>(null)
  useEffect(() => { api.request<RoleDto[]>('/api/roles').then(setRoles).catch((e) => setErr(e.message)) }, [api])
  return (
    <section>
      <h2>Roles</h2>
      {err && <p role="alert" style={{ color: '#b00020' }}>{err}</p>}
      <ul>{roles.map((r) => <li key={r.id}><strong>{r.name}</strong> ({r.code}){r.isSystem ? ' · sistema' : ''} — {r.permissions.length} permisos</li>)}</ul>
    </section>
  )
}
