import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { Permissions, type NumberSeriesDto } from '../api/types'

export default function Series() {
  const { can } = useSession()
  const s = useLoad<NumberSeriesDto>('/api/number-series')
  const [f, setF] = useState({ documentType: '', code: '', startNumber: 1 })
  const add = (e: FormEvent) => { e.preventDefault(); void s.act(() => s.api.request('/api/number-series', { method: 'POST', body: { ...f, code: f.code.toUpperCase() } })) }
  return (
    <section>
      <h2>Series de numeración</h2><Err msg={s.err} />
      <table><thead><tr><th>Documento</th><th>Serie</th><th>Siguiente</th><th>Estado</th><th /></tr></thead>
        <tbody>{s.data.map((x) => <tr key={x.id}><td>{x.documentType}</td><td>{x.code}</td><td>{x.nextNumber}</td><td>{x.isActive ? 'Activa' : 'Inactiva'}</td>
          <td>{can(Permissions.SettingsManage) && <button onClick={() => void s.act(() => s.api.request(`/api/number-series/${x.id}`, { method: 'PUT', body: { nextNumber: x.nextNumber, isActive: !x.isActive } }))}>{x.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>)}</tbody></table>
      {can(Permissions.SettingsManage) && <form onSubmit={add} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <input placeholder="sales.invoice" value={f.documentType} onChange={(e) => setF({ ...f, documentType: e.target.value })} required />
        <input placeholder="F001" maxLength={10} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} required />
        <input type="number" min={1} value={f.startNumber} onChange={(e) => setF({ ...f, startNumber: Number(e.target.value) })} />
        <button>Crear serie</button></form>}
      <p style={{ fontSize: 13, color: '#555' }}>El contador solo puede avanzar: retroceder repetiría números ya emitidos.</p>
    </section>
  )
}
