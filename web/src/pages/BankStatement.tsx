import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { TreasuryPerms, type CashAccountDto, type StatementView } from '../api/types'

/** Conciliación con el extracto del banco: lo inequívoco se casa al importar; el resto se casa o se descarta a mano. */
export default function BankStatement({ account, onChange, onClose }: { account: CashAccountDto; onChange: () => unknown; onClose: () => void }) {
  const { can, api } = useSession()
  const [view, setView] = useState<StatementView>({ lines: [], unmatched: [] })
  const [content, setContent] = useState('')
  const [choice, setChoice] = useState<Record<string, string>>({})
  const [dismissing, setDismissing] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)
  const may = can(TreasuryPerms.Reconcile)

  const wrap = useCallback(async (fn: () => Promise<unknown>) => { setErr(null); setMsg(null); try { await fn() } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }, [])
  const load = useCallback(async () => setView(await api.request<StatementView>(`/api/treasury/accounts/${account.id}/statement`)), [api, account.id])
  useEffect(() => { void wrap(load) }, [wrap, load])

  const act = (line: string, what: string, body?: unknown) => wrap(async () => {
    setView(await api.request<StatementView>(`/api/treasury/statement-lines/${line}/${what}`, { method: 'POST', body }))
    setDismissing(null); await onChange()
  })
  const upload = (e: FormEvent) => { e.preventDefault(); void wrap(async () => {
    const r = await api.request<{ imported: number; duplicates: number; matched: number }>(`/api/treasury/accounts/${account.id}/statement`, { method: 'POST', body: { content } })
    setContent(''); await load(); await onChange()
    setMsg(`${r.imported} movimientos importados, ${r.matched} casados; ${r.duplicates} ya estaban.`)
  }) }

  return (
    <div style={{ border: '1px solid #888', padding: 12, marginTop: 8 }}>
      <strong>Extracto de {account.name}</strong> <button onClick={onClose}>Cerrar</button>
      <Err msg={err} />
      {msg && <p role="status">{msg}</p>}
      {may && <form onSubmit={upload} style={{ display: 'flex', gap: 8, flexDirection: 'column', maxWidth: 640, margin: '8px 0' }}>
        <input type="file" accept=".csv,.txt" aria-label="Archivo del extracto" onChange={(e) => { const f = e.target.files?.[0]; if (f) void f.text().then(setContent) }} />
        <textarea placeholder={'Fecha;Descripción;Referencia;Importe\n10/12/2026;Abono;OP123;1180.00'} value={content} onChange={(e) => setContent(e.target.value)} rows={4} required aria-label="Contenido del extracto" />
        <small>CSV con encabezados Fecha, Descripción, Referencia (opcional) e Importe (negativo si sale), o Cargo y Abono. Cargar de nuevo no duplica.</small>
        <button>Importar extracto</button>
      </form>}
      <table><thead><tr><th>Fecha</th><th>Descripción</th><th>Referencia</th><th>Importe</th><th>Conciliación</th></tr></thead>
        <tbody>{view.lines.map((l) => {
          const candidates = view.unmatched.filter((p) => p.amount === l.amount)
          return <tr key={l.id}><td>{l.date}</td><td>{l.description}</td><td>{l.reference ?? ''}</td><td>{fmt(l.amount)}</td>
            <td>{l.paymentNumber ? <>{l.paymentNumber} {may && <button onClick={() => void act(l.id, 'unmatch')}>Desvincular</button>}</>
              : l.dismissedReason ? <>Descartada: {l.dismissedReason} {may && <button onClick={() => void act(l.id, 'unmatch')}>Recuperar</button>}</>
              : !may ? 'Pendiente' : <>
                {candidates.length > 0 ? <>
                  <select value={choice[l.id] ?? ''} onChange={(e) => setChoice({ ...choice, [l.id]: e.target.value })} aria-label={`Movimiento para ${l.description}`}>
                    <option value="">Elegir movimiento…</option>{candidates.map((p) => <option key={p.id} value={p.id}>{p.number} · {p.date} · {p.partnerName}</option>)}</select>
                  <button disabled={!choice[l.id]} onClick={() => void act(l.id, 'match', { paymentId: choice[l.id] })}>Casar</button></>
                  : <small>Sin movimiento de ese importe </small>}
                <button onClick={() => { setDismissing(l.id); setReason('') }}>Descartar</button></>}</td></tr>
        })}</tbody></table>
      {view.lines.length === 0 && <p><small>No hay extracto importado.</small></p>}
      {dismissing && <form onSubmit={(e) => { e.preventDefault(); void act(dismissing, 'dismiss', { reason }) }} style={{ display: 'flex', gap: 8, marginTop: 8 }}>
        <input placeholder="Motivo (p. ej. comisión registrada por asiento)" value={reason} onChange={(e) => setReason(e.target.value)} minLength={3} maxLength={200} required style={{ flex: 1 }} />
        <button>Confirmar descarte</button><button type="button" onClick={() => setDismissing(null)}>Cancelar</button></form>}
      {view.unmatched.length > 0 && <p><small>En libros y no en el banco: {view.unmatched.map((p) => `${p.number} (${fmt(p.amount)})`).join(', ')}.</small></p>}
    </div>
  )
}
