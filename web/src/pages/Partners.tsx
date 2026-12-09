import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { docError } from '../peruDocs'
import { MdPerms, type PartnerDto, type PartnerSummary } from '../api/types'

const DOC_TYPES: [string, string][] = [['6', 'RUC'], ['1', 'DNI'], ['4', 'Carné de extranjería'], ['7', 'Pasaporte'], ['A', 'Cédula diplomática'], ['0', 'Sin documento']]
const empty = { isCustomer: true, isSupplier: false, docType: '6', docNumber: '', legalName: '', tradeName: '', email: '', phone: '', address: '', paymentTermsDays: 0, creditLimit: 0, currencyCode: 'PEN', isActive: true }

export default function Partners() {
  const { can, api } = useSession()
  const manage = can(MdPerms.PartnersManage)
  const [q, setQ] = useState('')
  const [role, setRole] = useState('')
  const list = useLoad<PartnerSummary>(`/api/masterdata/partners?q=${encodeURIComponent(q)}${role ? `&role=${role}` : ''}`)
  const [form, setForm] = useState<(typeof empty & { id?: string }) | null>(null)
  const [detail, setDetail] = useState<PartnerDto | null>(null)
  const [contact, setContact] = useState({ name: '', role: '', email: '', phone: '' })
  const [err, setErr] = useState<string | null>(null)

  const docMsg = form ? docError(form.docType, form.docNumber) : null
  const nul = (s: string) => (s.trim() === '' ? null : s.trim())

  async function save(e: FormEvent) {
    e.preventDefault(); if (!form) return; setErr(null)
    const body = { ...form, docNumber: form.docType === '0' ? null : form.docNumber.trim(), tradeName: nul(form.tradeName), email: nul(form.email), phone: nul(form.phone), address: nul(form.address), udf: null }
    try {
      if (form.id) await api.request(`/api/masterdata/partners/${form.id}`, { method: 'PUT', body })
      else await api.request('/api/masterdata/partners', { method: 'POST', body })
      setForm(null); await list.load()
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  async function open(id: string) { setErr(null); try { setDetail(await api.request<PartnerDto>(`/api/masterdata/partners/${id}`)) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  async function edit(id: string) {
    try {
      const p = await api.request<PartnerDto>(`/api/masterdata/partners/${id}`)
      setForm({ id: p.id, isCustomer: p.isCustomer, isSupplier: p.isSupplier, docType: p.docType, docNumber: p.docNumber ?? '', legalName: p.legalName, tradeName: p.tradeName ?? '', email: p.email ?? '', phone: p.phone ?? '', address: p.address ?? '', paymentTermsDays: p.paymentTermsDays, creditLimit: p.creditLimit, currencyCode: p.currencyCode, isActive: p.isActive })
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }
  async function addContact(e: FormEvent) {
    e.preventDefault(); if (!detail) return
    try { await api.request(`/api/masterdata/partners/${detail.id}/contacts`, { method: 'POST', body: { name: contact.name, role: nul(contact.role), email: nul(contact.email), phone: nul(contact.phone) } }); setContact({ name: '', role: '', email: '', phone: '' }); await open(detail.id) }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }
  async function removeContact(cid: string) { if (!detail) return; try { await api.request(`/api/masterdata/partners/${detail.id}/contacts/${cid}`, { method: 'DELETE' }); await open(detail.id) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }

  return (
    <section>
      <h2>Socios de negocio</h2><Err msg={err ?? list.err} />
      <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
        <input placeholder="Buscar nombre, documento o código" value={q} onChange={(e) => setQ(e.target.value)} size={32} />
        <select value={role} onChange={(e) => setRole(e.target.value)}><option value="">Todos</option><option value="customer">Clientes</option><option value="supplier">Proveedores</option></select>
        {manage && <button onClick={() => setForm({ ...empty })}>Nuevo socio</button>}
      </div>
      {form && <form onSubmit={save} style={{ border: '1px solid #ccc', padding: 12, display: 'grid', gap: 8, marginBottom: 8 }}>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <label><input type="checkbox" checked={form.isCustomer} onChange={(e) => setForm({ ...form, isCustomer: e.target.checked })} /> Cliente</label>
          <label><input type="checkbox" checked={form.isSupplier} onChange={(e) => setForm({ ...form, isSupplier: e.target.checked })} /> Proveedor</label>
          <label><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Activo</label>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <select value={form.docType} onChange={(e) => setForm({ ...form, docType: e.target.value })}>{DOC_TYPES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
          <input placeholder="Número" value={form.docNumber} disabled={form.docType === '0'} onChange={(e) => setForm({ ...form, docNumber: e.target.value })} />
          {docMsg && <span style={{ color: '#b00020' }}>{docMsg}</span>}
        </div>
        <input placeholder="Razón social o nombre" value={form.legalName} onChange={(e) => setForm({ ...form, legalName: e.target.value })} required />
        <input placeholder="Nombre comercial" value={form.tradeName} onChange={(e) => setForm({ ...form, tradeName: e.target.value })} />
        <div style={{ display: 'flex', gap: 8 }}>
          <input placeholder="Correo" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} />
          <input placeholder="Teléfono" value={form.phone} onChange={(e) => setForm({ ...form, phone: e.target.value })} />
        </div>
        <input placeholder="Dirección" value={form.address} onChange={(e) => setForm({ ...form, address: e.target.value })} />
        <div style={{ display: 'flex', gap: 8 }}>
          <label>Días de crédito <input type="number" min={0} max={365} value={form.paymentTermsDays} onChange={(e) => setForm({ ...form, paymentTermsDays: Number(e.target.value) })} /></label>
          <label>Límite de crédito <input type="number" min={0} step="0.01" value={form.creditLimit} onChange={(e) => setForm({ ...form, creditLimit: Number(e.target.value) })} /></label>
        </div>
        <div style={{ display: 'flex', gap: 8 }}><button disabled={!!docMsg}>Guardar</button><button type="button" onClick={() => setForm(null)}>Cancelar</button></div>
      </form>}
      <table><thead><tr><th>Código</th><th>Documento</th><th>Nombre</th><th>Rol</th><th>Estado</th><th /></tr></thead>
        <tbody>{list.data.map((p) => <tr key={p.id}><td>{p.code}</td><td>{p.docNumber ?? '—'}</td><td>{p.legalName}</td><td>{[p.isCustomer && 'Cliente', p.isSupplier && 'Proveedor'].filter(Boolean).join(' / ')}</td><td>{p.isActive ? 'Activo' : 'Inactivo'}</td>
          <td><button onClick={() => void open(p.id)}>Ver</button> {manage && <button onClick={() => void edit(p.id)}>Editar</button>}</td></tr>)}</tbody></table>
      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.code} · {detail.legalName}</h3>
        <p>{detail.email ?? ''} {detail.phone ?? ''} {detail.address ?? ''}</p>
        <p>Crédito: {detail.paymentTermsDays} días · límite {detail.currencyCode} {detail.creditLimit}</p>
        <h4>Contactos</h4>
        <ul>{detail.contacts.map((c) => <li key={c.id}>{c.name} {c.role && `(${c.role})`} {c.email} {c.phone} {manage && <button onClick={() => void removeContact(c.id)}>Quitar</button>}</li>)}</ul>
        {manage && <form onSubmit={addContact} style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <input placeholder="Nombre" value={contact.name} onChange={(e) => setContact({ ...contact, name: e.target.value })} required />
          <input placeholder="Cargo" value={contact.role} onChange={(e) => setContact({ ...contact, role: e.target.value })} />
          <input placeholder="Correo" value={contact.email} onChange={(e) => setContact({ ...contact, email: e.target.value })} />
          <input placeholder="Teléfono" value={contact.phone} onChange={(e) => setContact({ ...contact, phone: e.target.value })} />
          <button>Agregar contacto</button></form>}
        <button onClick={() => setDetail(null)} style={{ marginTop: 8 }}>Cerrar</button>
      </div>}
    </section>
  )
}
