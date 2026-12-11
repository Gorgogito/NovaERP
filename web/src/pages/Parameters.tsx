import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { Permissions, type ParameterDto } from '../api/types'
import { todayPe } from '../dates'
import TaxRegistries from './TaxRegistries'

export default function Parameters() {
  const { can } = useSession()
  const p = useLoad<ParameterDto>('/api/parameters')
  const [f, setF] = useState({ key: '', validFrom: todayPe(), value: '', source: '' })
  const add = (e: FormEvent) => { e.preventDefault(); void p.act(() => p.api.request('/api/parameters', { method: 'POST', body: f })) }
  return (
    <section>
      <h2>Parámetros con vigencia</h2><Err msg={p.err} />
      <table><thead><tr><th>Clave</th><th>Vigente desde</th><th>Valor</th><th>Fuente</th></tr></thead>
        <tbody>{p.data.map((x) => <tr key={x.key + x.validFrom}><td>{x.key}</td><td>{x.validFrom}</td><td>{x.value}</td><td>{x.source}</td></tr>)}</tbody></table>
      {can(Permissions.SettingsManage) && <form onSubmit={add} style={{ display: 'flex', gap: 8, margin: '8px 0', flexWrap: 'wrap' }}>
        <input placeholder="clave.parametro" value={f.key} onChange={(e) => setF({ ...f, key: e.target.value })} required />
        <input type="date" value={f.validFrom} onChange={(e) => setF({ ...f, validFrom: e.target.value })} required />
        <input placeholder="Valor" value={f.value} onChange={(e) => setF({ ...f, value: e.target.value })} required />
        <input placeholder="Fuente (norma o decisión)" value={f.source} onChange={(e) => setF({ ...f, source: e.target.value })} required minLength={3} />
        <button>Registrar vigencia</button></form>}
      <p style={{ fontSize: 13, color: '#555' }}>Los parámetros no se editan: una corrección es una vigencia nueva con su fuente.</p>
      <p style={{ fontSize: 13, color: '#555' }}>Si SUNAT designó a la empresa agente de retención o de percepción, registre <code>tax.retention_agent</code> o <code>tax.perception_agent</code> con valor <code>true</code>.</p>
      <TaxRegistries />
    </section>
  )
}
