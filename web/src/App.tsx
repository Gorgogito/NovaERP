import { useState } from 'react'
import { SessionProvider, useSession } from './session'
import { Permissions } from './api/types'
import Login from './pages/Login'
import Users from './pages/Users'
import Roles from './pages/Roles'
import Audit from './pages/Audit'

type Page = 'users' | 'roles' | 'audit'

function Shell() {
  const { me, ready, signOut, can } = useSession()
  const [page, setPage] = useState<Page>('users')
  if (!ready) return <p style={{ margin: '3rem' }}>Cargando…</p>
  if (!me) return <Login />
  const tabs: [Page, string, string][] = [['users', 'Usuarios', Permissions.UsersRead], ['roles', 'Roles', Permissions.RolesRead], ['audit', 'Auditoría', Permissions.AuditRead]]
  const allowed = tabs.filter(([, , p]) => can(p))
  const current = allowed.find(([k]) => k === page) ?? allowed[0]
  return (
    <div style={{ fontFamily: 'system-ui, sans-serif', margin: '1.5rem auto', maxWidth: 960 }}>
      <header style={{ display: 'flex', gap: 12, alignItems: 'center' }}>
        <strong>NovaERP · {me.tenant}</strong>
        <nav style={{ display: 'flex', gap: 8, flex: 1 }}>{allowed.map(([k, label]) => <button key={k} onClick={() => setPage(k)} aria-current={current?.[0] === k}>{label}</button>)}</nav>
        <span>{me.displayName}</span><button onClick={() => void signOut()}>Salir</button>
      </header>
      {!current ? <p>No tiene permisos para ningún módulo.</p> : current[0] === 'users' ? <Users /> : current[0] === 'roles' ? <Roles /> : <Audit />}
    </div>
  )
}

export default function App() { return <SessionProvider><Shell /></SessionProvider> }
