import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { CrmPerms, type OpportunityDto, type OpportunitySummary, type PipelineRow, type StageDto } from '../api/types'

export default function Crm() {
  const { can, api } = useSession()
  const manage = can(CrmPerms.Manage)
  const opps = useLoad<OpportunitySummary>('/api/crm/opportunities?take=200')
  const stages = useLoad<StageDto>('/api/crm/stages')
  const pipe = useLoad<PipelineRow>('/api/crm/pipeline')
  const [detail, setDetail] = useState<OpportunityDto | null>(null)
  const [form, setForm] = useState<{ title: string; prospectName: string; amount: string; expectedClose: string } | null>(null)
  const [act, setAct] = useState({ kind: 'call', subject: '' })
  const [err, setErr] = useState<string | null>(null)

  const reload = async () => { await Promise.all([opps.load(), pipe.load()]) }
  const run = async (fn: () => Promise<unknown>) => { setErr(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }

  const create = (e: FormEvent) => { e.preventDefault(); if (!form) return
    void run(async () => {
      await api.request('/api/crm/opportunities', { method: 'POST', body: { title: form.title, partnerId: null, prospectName: form.prospectName, contactName: null, contactEmail: null, contactPhone: null, amount: Number(form.amount || 0), currencyCode: 'PEN', expectedClose: form.expectedClose || null, ownerUserId: null, source: null, notes: null } })
      setForm(null); await reload()
    }) }
  const open = (id: string) => run(async () => setDetail(await api.request<OpportunityDto>(`/api/crm/opportunities/${id}`)))
  const move = (id: string, stageCode: string) => run(async () => {
    const lostReason = stageCode === 'lost' ? window.prompt('Motivo de pérdida:') ?? '' : null
    if (stageCode === 'lost' && !lostReason?.trim()) return
    setDetail(await api.request<OpportunityDto>(`/api/crm/opportunities/${id}/stage`, { method: 'POST', body: { stageCode, lostReason } })); await reload()
  })
  const addAct = (e: FormEvent) => { e.preventDefault(); if (!detail) return
    void run(async () => { await api.request(`/api/crm/opportunities/${detail.id}/activities`, { method: 'POST', body: { kind: act.kind, subject: act.subject, dueAt: null, notes: null } }); setAct({ kind: 'call', subject: '' }); await open(detail.id) }) }
  const done = (aid: string) => detail && run(async () => { await api.request(`/api/crm/opportunities/${detail.id}/activities/${aid}/done`, { method: 'POST' }); await open(detail.id) })

  const total = pipe.data.filter((r) => !['won', 'lost'].includes(r.stageCode))
  return (
    <section>
      <h2>CRM · Embudo de ventas</h2><Err msg={err ?? opps.err} />
      <p>Oportunidades abiertas: <strong>{total.reduce((s, r) => s + r.count, 0)}</strong> · Monto: <strong>{fmt(total.reduce((s, r) => s + r.amount, 0))}</strong> · Ponderado: <strong>{fmt(total.reduce((s, r) => s + r.weighted, 0))}</strong></p>
      {manage && !form && <button onClick={() => setForm({ title: '', prospectName: '', amount: '', expectedClose: '' })}>Nueva oportunidad</button>}
      {form && <form onSubmit={create} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' }}>
        <input placeholder="Título" value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} required />
        <input placeholder="Prospecto" value={form.prospectName} onChange={(e) => setForm({ ...form, prospectName: e.target.value })} required />
        <input type="number" min={0} step="0.01" placeholder="Monto" value={form.amount} onChange={(e) => setForm({ ...form, amount: e.target.value })} />
        <input type="date" value={form.expectedClose} onChange={(e) => setForm({ ...form, expectedClose: e.target.value })} />
        <button>Crear</button><button type="button" onClick={() => setForm(null)}>Cancelar</button></form>}
      <div style={{ display: 'flex', gap: 8, overflowX: 'auto', marginTop: 8 }}>
        {stages.data.map((s) => {
          const row = pipe.data.find((r) => r.stageCode === s.code)
          return <div key={s.code} style={{ minWidth: 190, border: '1px solid #ccc', padding: 8 }}>
            <strong>{s.name}</strong> <small>({s.probability}%)</small><br /><small>{row?.count ?? 0} · {fmt(row?.amount ?? 0)}</small>
            {opps.data.filter((o) => o.stageCode === s.code).map((o) => <div key={o.id} onClick={() => void open(o.id)} style={{ border: '1px solid #ddd', margin: '6px 0', padding: 6, cursor: 'pointer' }}>
              <div>{o.title}</div><small>{o.displayName} · {o.currencyCode} {fmt(o.amount)}</small></div>)}
          </div>
        })}
      </div>
      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.number} · {detail.title}</h3>
        <p>{detail.displayName} · {detail.currencyCode} {fmt(detail.amount)} · Etapa: <strong>{detail.stageName}</strong> {detail.lostReason && `(${detail.lostReason})`}</p>
        {manage && <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>{stages.data.filter((s) => s.code !== detail.stageCode).map((s) => <button key={s.code} onClick={() => void move(detail.id, s.code)}>→ {s.name}</button>)}</div>}
        <h4>Actividades</h4>
        <ul>{detail.activities.map((a) => <li key={a.id}>{a.doneAt ? '✓ ' : ''}[{a.kind}] {a.subject} {manage && !a.doneAt && <button onClick={() => void done(a.id)}>Hecha</button>}</li>)}</ul>
        {manage && <form onSubmit={addAct} style={{ display: 'flex', gap: 8 }}>
          <select value={act.kind} onChange={(e) => setAct({ ...act, kind: e.target.value })}><option value="call">Llamada</option><option value="meeting">Reunión</option><option value="email">Correo</option><option value="task">Tarea</option></select>
          <input placeholder="Asunto" value={act.subject} onChange={(e) => setAct({ ...act, subject: e.target.value })} required /><button>Agregar</button></form>}
        <h4>Historial</h4>
        <ul>{detail.history.map((h, i) => <li key={i}>{new Date(h.at).toLocaleString('es-PE')} · {h.fromStage ?? '—'} → {h.toStage} {h.username && `(${h.username})`}</li>)}</ul>
        <button onClick={() => setDetail(null)}>Cerrar</button>
      </div>}
    </section>
  )
}
