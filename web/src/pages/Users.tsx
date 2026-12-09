import { useCallback, useEffect, useState } from 'react'
import { useSession } from '../session'
import { Permissions, type UserDto } from '../api/types'

export default function Users() {
  const { api, can } = useSession()
  const [users, setUsers] = useState<UserDto[]>([])
  const [err, setErr] = useState<string | null>(null)
  const load = useCallback(() => api.request<UserDto[]>('/api/users').then(setUsers).catch((e) => setErr(e.message)), [api])
  useEffect(() => { void load() }, [load])

  async function toggle(u: UserDto) {
    setErr(null)
    try {
      await api.request(`/api/users/${u.id}`, { method: 'PUT', body: { displayName: u.displayName, email: u.email, isActive: !u.isActive, roles: u.roles } })
      await load()
    } catch (e) { setErr(e instanceof Error ? e.message : 'Error') }
  }

  return (
    <section>
      <h2>Usuarios</h2>
      {err && <p role="alert" style={{ color: '#b00020' }}>{err}</p>}
      <table><thead><tr><th>Usuario</th><th>Nombre</th><th>Roles</th><th>Estado</th><th /></tr></thead>
        <tbody>{users.map((u) => (
          <tr key={u.id}><td>{u.username}</td><td>{u.displayName}</td><td>{u.roles.join(', ')}</td><td>{u.isActive ? 'Activo' : 'Inactivo'}</td>
            <td>{can(Permissions.UsersManage) && <button onClick={() => toggle(u)}>{u.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>
        ))}</tbody></table>
    </section>
  )
}
