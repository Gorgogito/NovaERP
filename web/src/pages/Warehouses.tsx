import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { InvPerms, type WarehouseDto } from '../api/types'

export default function Warehouses() {
  const { can } = useSession()
  const w = useLoad<WarehouseDto>('/api/inventory/warehouses')
  const [f, setF] = useState({ code: '', name: '', establishment: '0000' })
  const add = (e: FormEvent) => { e.preventDefault(); void w.act(() => w.api.request('/api/inventory/warehouses', { method: 'POST', body: { ...f, code: f.code.toUpperCase(), isActive: true } })).then((ok) => ok && setF({ code: '', name: '', establishment: '0000' })) }
  const manage = can(InvPerms.Manage)
  return (
    <section>
      <h2>Almacenes</h2><Err msg={w.err} />
      <table><thead><tr><th>Código</th><th>Nombre</th><th>Establecimiento</th><th>Estado</th><th /></tr></thead>
        <tbody>{w.data.map((x) => <tr key={x.id}><td>{x.code}</td><td>{x.name}</td><td>{x.establishment}</td><td>{x.isActive ? 'Activo' : 'Inactivo'}</td>
          <td>{manage && <button onClick={() => void w.act(() => w.api.request(`/api/inventory/warehouses/${x.id}`, { method: 'PUT', body: { code: x.code, name: x.name, isActive: !x.isActive } }))}>{x.isActive ? 'Desactivar' : 'Activar'}</button>}</td></tr>)}</tbody></table>
      {manage && <form onSubmit={add} style={{ display: 'flex', gap: 8, margin: '8px 0' }}>
        <input placeholder="Código" maxLength={10} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} required />
        <input placeholder="Nombre" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} required /><input placeholder="Establecimiento" title="Código del establecimiento anexo en el RUC (0000 domicilio fiscal)" value={f.establishment} onChange={(e) => setF({ ...f, establishment: e.target.value })} pattern="[0-9]{4}" maxLength={4} required style={{ width: 110 }} /><button>Crear almacén</button></form>}
      <p style={{ fontSize: 13, color: '#555' }}>Un almacén con stock no se puede desactivar: transfiera primero las existencias.</p>
    </section>
  )
}
