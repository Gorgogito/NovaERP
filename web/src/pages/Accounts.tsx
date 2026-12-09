import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { AccPerms, type AccountDto } from '../api/types'

export default function Accounts() {
  const { can } = useSession()
  const manage = can(AccPerms.AccountsManage)
  const [q, setQ] = useState('')
  const a = useLoad<AccountDto>(`/api/accounting/accounts?q=${encodeURIComponent(q)}`)
  const [f, setF] = useState({ code: '', name: '', nature: 'debit', isPosting: true })
  const add = (e: FormEvent) => { e.preventDefault(); void a.act(() => a.api.request('/api/accounting/accounts', { method: 'POST', body: f })) }
  return (
    <section>
      <h2>Plan de cuentas</h2><Err msg={a.err} />
      <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <input placeholder="Buscar por código o nombre" value={q} onChange={(e) => setQ(e.target.value)} />
        {manage && <button onClick={() => void a.act(() => a.api.request('/api/accounting/accounts/load-template', { method: 'POST' }))}>Cargar plantilla inicial</button>}
      </div>
      <p style={{ fontSize: 13, color: '#8a5a00' }}>La plantilla inicial es reducida y no está validada: debe revisarla un contador antes de uso real.</p>
      <table><thead><tr><th>Código</th><th>Nombre</th><th>Naturaleza</th><th>Tipo</th><th>Estado</th><th /></tr></thead>
        <tbody>{a.data.map((x) => <tr key={x.code}><td>{x.code}</td><td>{x.name}</td><td>{x.nature === 'debit' ? 'Deudora' : 'Acreedora'}</td><td>{x.isPosting ? 'Detalle' : 'Agrupadora'}</td><td>{x.isActive ? 'Activa' : 'Inactiva'}</td>
          <td>{manage && <button onClick={() => void a.act(() => a.api.request(`/api/accounting/accounts/${x.code}`, { method: 'PUT', body: { name: x.name, isActive: !x.isActive } }))}>{x.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>)}</tbody></table>
      {manage && <form onSubmit={add} style={{ display: 'flex', gap: 8, margin: '8px 0', flexWrap: 'wrap' }}>
        <input placeholder="Código" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} required pattern="[0-9]{2,12}" />
        <input placeholder="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} required />
        <select value={f.nature} onChange={(e) => setF({ ...f, nature: e.target.value })}><option value="debit">Deudora</option><option value="credit">Acreedora</option></select>
        <label><input type="checkbox" checked={f.isPosting} onChange={(e) => setF({ ...f, isPosting: e.target.checked })} /> Admite asientos</label>
        <button>Crear cuenta</button></form>}
    </section>
  )
}
