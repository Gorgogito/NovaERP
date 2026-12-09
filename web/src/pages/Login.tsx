import { useState, type FormEvent } from 'react'
import { useSession } from '../session'

export default function Login() {
  const { signIn, api } = useSession()
  const [tenant, setTenant] = useState(api.tenant ?? '')
  const [user, setUser] = useState('')
  const [pw, setPw] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault(); setBusy(true); setErr(null)
    try { await signIn(tenant.trim().toLowerCase(), user.trim(), pw) }
    catch (x) { setErr(x instanceof Error ? x.message : 'No se pudo iniciar sesión.') }
    finally { setBusy(false) }
  }

  return (
    <form onSubmit={submit} style={{ display: 'grid', gap: 12, maxWidth: 320, margin: '4rem auto' }}>
      <h1>NovaERP</h1>
      <label>Empresa<input value={tenant} onChange={(e) => setTenant(e.target.value)} required autoComplete="organization" /></label>
      <label>Usuario<input value={user} onChange={(e) => setUser(e.target.value)} required autoComplete="username" /></label>
      <label>Contraseña<input type="password" value={pw} onChange={(e) => setPw(e.target.value)} required autoComplete="current-password" /></label>
      {err && <p role="alert" style={{ color: '#b00020' }}>{err}</p>}
      <button disabled={busy}>{busy ? 'Ingresando…' : 'Ingresar'}</button>
    </form>
  )
}
