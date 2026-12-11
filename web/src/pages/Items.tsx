import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { MdPerms, type ItemDto, type UomDto } from '../api/types'

const KINDS: [string, string][] = [['inventory', 'Inventariable'], ['service', 'Servicio'], ['non_inventory', 'No inventariable']]
const TAX: [string, string][] = [['taxed', 'Gravado con IGV'], ['exempt', 'Exonerado'], ['unaffected', 'Inafecto']]
const EXISTENCE: Record<string, string> = { '01': 'Mercadería', '02': 'Producto terminado', '03': 'Materia prima', '04': 'Envases', '05': 'Suministros', '99': 'Otros' }
const empty = { code: '', name: '', kind: 'inventory', uomCode: 'NIU', isSold: true, isPurchased: true, taxAffectation: 'taxed', listPrice: 0, currencyCode: 'PEN', isActive: true, existenceType: '01' }

export default function Items() {
  const { can } = useSession()
  const manage = can(MdPerms.ItemsManage)
  const [q, setQ] = useState('')
  const items = useLoad<ItemDto>(`/api/masterdata/items?q=${encodeURIComponent(q)}`)
  const uoms = useLoad<UomDto>('/api/masterdata/uoms')
  const [form, setForm] = useState<(typeof empty & { id?: string }) | null>(null)
  const submit = (e: FormEvent) => {
    e.preventDefault(); if (!form) return
    const body = { ...form, udf: null }
    void items.act(() => form.id ? items.api.request(`/api/masterdata/items/${form.id}`, { method: 'PUT', body }) : items.api.request('/api/masterdata/items', { method: 'POST', body })).then((ok) => ok && setForm(null))
  }
  return (
    <section>
      <h2>Artículos</h2><Err msg={items.err ?? uoms.err} />
      <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <input placeholder="Buscar nombre o código" value={q} onChange={(e) => setQ(e.target.value)} />
        {manage && <button onClick={() => setForm({ ...empty })}>Nuevo artículo</button>}
      </div>
      {form && <form onSubmit={submit} style={{ border: '1px solid #ccc', padding: 12, display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 8 }}>
        <input placeholder="Código" value={form.code} disabled={!!form.id} onChange={(e) => setForm({ ...form, code: e.target.value.toUpperCase() })} required />
        <input placeholder="Nombre" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required />
        <select value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value })}>{KINDS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
        <select value={form.uomCode} onChange={(e) => setForm({ ...form, uomCode: e.target.value })}>{uoms.data.map((u) => <option key={u.code} value={u.code}>{u.code} · {u.name}</option>)}</select>
        <select value={form.taxAffectation} onChange={(e) => setForm({ ...form, taxAffectation: e.target.value })}>{TAX.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
        <select value={form.existenceType} onChange={(e) => setForm({ ...form, existenceType: e.target.value })} aria-label="Tipo de existencia">{Object.entries(EXISTENCE).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
        <input type="number" min={0} step="0.01" value={form.listPrice} onChange={(e) => setForm({ ...form, listPrice: Number(e.target.value) })} />
        <label><input type="checkbox" checked={form.isSold} onChange={(e) => setForm({ ...form, isSold: e.target.checked })} /> Se vende</label>
        <label><input type="checkbox" checked={form.isPurchased} onChange={(e) => setForm({ ...form, isPurchased: e.target.checked })} /> Se compra</label>
        <label><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Activo</label>
        <button>Guardar</button><button type="button" onClick={() => setForm(null)}>Cancelar</button>
      </form>}
      <table><thead><tr><th>Código</th><th>Nombre</th><th>Tipo</th><th>Unidad</th><th>IGV</th><th>Precio</th><th>Estado</th><th /></tr></thead>
        <tbody>{items.data.map((i) => <tr key={i.id}><td>{i.code}</td><td>{i.name}</td><td>{KINDS.find(([v]) => v === i.kind)?.[1]}</td><td>{i.uomCode}</td><td>{TAX.find(([v]) => v === i.taxAffectation)?.[1]}</td><td>{i.currencyCode} {fmt(i.listPrice)}</td><td>{i.isActive ? 'Activo' : 'Inactivo'}</td>
          <td>{manage && <button onClick={() => setForm({ ...i })}>Editar</button>}</td></tr>)}</tbody></table>
    </section>
  )
}
