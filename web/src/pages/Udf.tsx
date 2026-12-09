import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { Permissions, type UdfDefinitionDto } from '../api/types'

const TYPES = ['text', 'number', 'date', 'boolean', 'list']

export default function Udf() {
  const { can } = useSession()
  const u = useLoad<UdfDefinitionDto>('/api/udf')
  const [f, setF] = useState({ entity: '', key: '', label: '', dataType: 'text', required: false, options: '', isSearchable: false })
  const add = (e: FormEvent) => {
    e.preventDefault()
    const options = f.dataType === 'list' ? f.options.split(',').map((o) => o.trim()).filter(Boolean) : null
    void u.act(() => u.api.request('/api/udf', { method: 'POST', body: { ...f, options, sortOrder: 0 } }))
  }
  const toggle = (d: UdfDefinitionDto) => u.act(() => u.api.request(`/api/udf/${d.id}`, { method: 'PUT', body: { label: d.label, required: d.required, options: d.options, isSearchable: d.isSearchable, isActive: !d.isActive, sortOrder: d.sortOrder } }))
  return (
    <section>
      <h2>Campos de usuario</h2><Err msg={u.err} />
      <table><thead><tr><th>Entidad</th><th>Clave</th><th>Etiqueta</th><th>Tipo</th><th>Obligatorio</th><th>Estado</th><th /></tr></thead>
        <tbody>{u.data.map((d) => <tr key={d.id}><td>{d.entity}</td><td>{d.key}</td><td>{d.label}</td><td>{d.dataType}{d.options ? ` (${d.options.join(', ')})` : ''}</td><td>{d.required ? 'Sí' : 'No'}</td><td>{d.isActive ? 'Activo' : 'Inactivo'}</td>
          <td>{can(Permissions.SettingsManage) && <button onClick={() => void toggle(d)}>{d.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>)}</tbody></table>
      {can(Permissions.SettingsManage) && <form onSubmit={add} style={{ display: 'flex', gap: 8, margin: '8px 0', flexWrap: 'wrap' }}>
        <input placeholder="bp.partner" value={f.entity} onChange={(e) => setF({ ...f, entity: e.target.value })} required />
        <input placeholder="clave" value={f.key} onChange={(e) => setF({ ...f, key: e.target.value })} required />
        <input placeholder="Etiqueta" value={f.label} onChange={(e) => setF({ ...f, label: e.target.value })} required />
        <select value={f.dataType} onChange={(e) => setF({ ...f, dataType: e.target.value })}>{TYPES.map((t) => <option key={t}>{t}</option>)}</select>
        {f.dataType === 'list' && <input placeholder="Opciones separadas por coma" value={f.options} onChange={(e) => setF({ ...f, options: e.target.value })} required />}
        <label><input type="checkbox" checked={f.required} onChange={(e) => setF({ ...f, required: e.target.checked })} /> Obligatorio</label>
        <label><input type="checkbox" checked={f.isSearchable} onChange={(e) => setF({ ...f, isSearchable: e.target.checked })} /> Buscable</label>
        <button>Crear campo</button></form>}
      <p style={{ fontSize: 13, color: '#555' }}>La clave y el tipo no cambian jamás; desactivar un campo conserva sus datos.</p>
    </section>
  )
}
