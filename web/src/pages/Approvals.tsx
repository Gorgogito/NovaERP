import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { ApprPerms, type RequestDetail, type RequestSummary, type TemplateDto } from '../api/types'

const num = (t: string) => (t.trim() === '' ? null : Number(t))
const STATUS: Record<string, string> = { pending: 'Pendiente', approved: 'Aprobada', rejected: 'Rechazada', cancelled: 'Cancelada' }

export default function Approvals() {
  const { can, api } = useSession()
  const inbox = useLoad<RequestSummary>('/api/approvals/inbox')
  const reqs = useLoad<RequestSummary>('/api/approvals/requests?take=50')
  const tpls = useLoad<TemplateDto>('/api/approvals/templates')
  const [detail, setDetail] = useState<RequestDetail | null>(null)
  const [comment, setComment] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [tpl, setTpl] = useState({ name: '', documentType: 'sales.order', amountMin: '', amountMax: '', discountMin: '', approvers: '', required: '1' })

  const wrap = async (fn: () => Promise<unknown>) => { setErr(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const show = (id: string) => wrap(async () => setDetail(await api.request<RequestDetail>(`/api/approvals/requests/${id}`)))
  const decide = (id: string, decision: 'approve' | 'reject') => wrap(async () => {
    await api.request(`/api/approvals/requests/${id}/decide`, { method: 'POST', body: { decision, comment: comment.trim() || null } })
    setComment(''); setDetail(null); await Promise.all([inbox.load(), reqs.load()])
  })
  const saveTpl = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    await api.request('/api/approvals/templates', { method: 'POST', body: { documentType: tpl.documentType, name: tpl.name, isActive: true, amountMin: num(tpl.amountMin), amountMax: num(tpl.amountMax), discountMin: num(tpl.discountMin),
      stages: [{ stageNo: 1, approvers: tpl.approvers.split(',').map((s) => s.trim()).filter(Boolean), required: Number(tpl.required) }] } })
    setTpl({ ...tpl, name: '', amountMin: '', amountMax: '', discountMin: '', approvers: '' }); await tpls.load()
  }) }

  return (
    <section>
      <h2>Aprobaciones</h2><Err msg={err ?? inbox.err ?? reqs.err ?? tpls.err} />
      {can(ApprPerms.Decide) && <><h3>Mi bandeja</h3>
        {inbox.data.length === 0 ? <p>No tiene solicitudes por decidir.</p> :
          <table><thead><tr><th>Documento</th><th>Solicitó</th><th>Monto</th><th /></tr></thead><tbody>{inbox.data.map((r) => <tr key={r.id}><td>{r.documentNumber}</td><td>{r.requestedByName}</td><td>{fmt(r.facts.amount ?? 0)}</td><td><button onClick={() => void show(r.id)}>Revisar</button></td></tr>)}</tbody></table>}</>}
      <h3>Solicitudes</h3>
      <table><thead><tr><th>Documento</th><th>Estado</th><th>Solicitó</th><th>Monto</th><th /></tr></thead><tbody>{reqs.data.map((r) => <tr key={r.id}><td>{r.documentNumber}</td><td>{STATUS[r.status] ?? r.status}</td><td>{r.requestedByName}</td><td>{fmt(r.facts.amount ?? 0)}</td><td><button onClick={() => void show(r.id)}>Ver</button></td></tr>)}</tbody></table>
      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.summary.documentNumber} · {STATUS[detail.summary.status]}</h3>
        {detail.stages.map((s) => <p key={s.seq}><strong>Etapa {s.seq}</strong> ({s.templateName}): {s.approvals}/{s.required} · {s.status} · aprobadores: {s.approvers.join(', ')}
          {s.decisions.map((d, i) => <span key={i} style={{ display: 'block', marginLeft: 12 }}>{d.username}: {d.decision === 'approve' ? 'aprobó' : 'rechazó'}{d.comment ? ` — ${d.comment}` : ''}</span>)}</p>)}
        {detail.summary.status === 'pending' && can(ApprPerms.Decide) && <div style={{ display: 'flex', gap: 8 }}>
          <input placeholder="Comentario (obligatorio al rechazar)" value={comment} onChange={(e) => setComment(e.target.value)} style={{ flex: 1 }} />
          <button onClick={() => void decide(detail.summary.id, 'approve')}>Aprobar</button><button onClick={() => void decide(detail.summary.id, 'reject')}>Rechazar</button></div>}
        <button onClick={() => setDetail(null)} style={{ marginTop: 8 }}>Cerrar</button>
      </div>}
      <h3>Plantillas</h3>
      <table><thead><tr><th>Nombre</th><th>Documento</th><th>Condición</th><th>Etapas</th></tr></thead><tbody>{tpls.data.map((t) => <tr key={t.id}><td>{t.name}{t.isActive ? '' : ' (inactiva)'}</td><td>{t.documentType === 'sales.order' ? 'Pedido de venta' : t.documentType === 'purchasing.order' ? 'Orden de compra' : t.documentType}</td>
        <td>{[t.amountMin != null && `monto ≥ ${fmt(t.amountMin)}`, t.amountMax != null && `monto < ${fmt(t.amountMax)}`, t.discountMin != null && `descuento ≥ ${t.discountMin}%`].filter(Boolean).join(' y ')}</td>
        <td>{t.stages.map((s) => `${s.stageNo}: ${s.required} de ${s.approvers.join('/')}`).join(' → ')}</td></tr>)}</tbody></table>
      {can(ApprPerms.Manage) && <form onSubmit={saveTpl} style={{ border: '1px solid #ccc', padding: 12, marginTop: 8, display: 'grid', gap: 8 }}>
        <strong>Nueva plantilla (una etapa)</strong>
        <label>Documento <select value={tpl.documentType} onChange={(e) => setTpl({ ...tpl, documentType: e.target.value })}>
          <option value="sales.order">Pedido de venta</option><option value="purchasing.order">Orden de compra</option></select></label>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <input placeholder="Nombre" value={tpl.name} onChange={(e) => setTpl({ ...tpl, name: e.target.value })} required />
          <input placeholder="Monto mínimo" inputMode="decimal" value={tpl.amountMin} onChange={(e) => setTpl({ ...tpl, amountMin: e.target.value })} />
          <input placeholder="Monto máximo" inputMode="decimal" value={tpl.amountMax} onChange={(e) => setTpl({ ...tpl, amountMax: e.target.value })} />
          <input placeholder="Descuento mín. %" inputMode="decimal" value={tpl.discountMin} onChange={(e) => setTpl({ ...tpl, discountMin: e.target.value })} />
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <input placeholder="Aprobadores: role:gerente, user:<id>" value={tpl.approvers} onChange={(e) => setTpl({ ...tpl, approvers: e.target.value })} required style={{ flex: 1 }} />
          <input type="number" min={1} value={tpl.required} onChange={(e) => setTpl({ ...tpl, required: e.target.value })} style={{ width: 70 }} title="Aprobaciones requeridas" />
          <button>Crear</button></div>
      </form>}
    </section>
  )
}
