import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt, toCents } from '../money'
import { AccPerms, type AccountDto, type JournalEntryDto, type JournalEntrySummary } from '../api/types'
import { todayPe } from '../dates'

interface Line { account: string; debit: string; credit: string }
const blank = (): Line => ({ account: '', debit: '', credit: '' })

export default function Entries() {
  const { can, api } = useSession()
  const list = useLoad<JournalEntrySummary>('/api/accounting/entries?take=50')
  const accounts = useLoad<AccountDto>('/api/accounting/accounts?onlyActive=true')
  const [detail, setDetail] = useState<JournalEntryDto | null>(null)
  const [open, setOpen] = useState(false)
  const [date, setDate] = useState(() => todayPe())
  const [desc, setDesc] = useState('')
  const [lines, setLines] = useState<Line[]>([blank(), blank()])
  const [err, setErr] = useState<string | null>(null)

  const cents = lines.map((l) => [toCents(l.debit), toCents(l.credit)] as const)
  const invalid = cents.some(([d, c]) => d === null || c === null)
  const totalD = cents.reduce((s, [d]) => s + (d ?? 0), 0), totalC = cents.reduce((s, [, c]) => s + (c ?? 0), 0)
  const balanced = !invalid && totalD === totalC && totalD > 0
  const posting = accounts.data.filter((a) => a.isPosting)
  const setLine = (i: number, patch: Partial<Line>) => setLines(lines.map((l, k) => (k === i ? { ...l, ...patch } : l)))

  async function submit(e: FormEvent) {
    e.preventDefault(); setErr(null)
    const body = { date, description: desc, reference: null, lines: lines.filter((l) => l.account).map((l) => ({ accountCode: l.account, debit: (toCents(l.debit) ?? 0) / 100, credit: (toCents(l.credit) ?? 0) / 100 })) }
    try {
      await api.request('/api/accounting/entries', { method: 'POST', body })
      setOpen(false); setDesc(''); setLines([blank(), blank()]); await list.load()
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  async function show(id: string) { setErr(null); try { setDetail(await api.request<JournalEntryDto>(`/api/accounting/entries/${id}`)) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  async function reverse(id: string) {
    const reason = window.prompt('Motivo de la reversa (opcional):') ?? ''
    try { await api.request(`/api/accounting/entries/${id}/reverse`, { method: 'POST', body: { date: null, reason } }); setDetail(null); await list.load() }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  return (
    <section>
      <h2>Asientos contables</h2><Err msg={err ?? list.err} />
      {can(AccPerms.EntriesPost) && !open && <button onClick={() => setOpen(true)}>Nuevo asiento</button>}
      {open && <form onSubmit={submit} style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0', display: 'grid', gap: 8 }}>
        <div style={{ display: 'flex', gap: 8 }}>
          <input type="date" value={date} onChange={(e) => setDate(e.target.value)} required />
          <input style={{ flex: 1 }} placeholder="Glosa" value={desc} onChange={(e) => setDesc(e.target.value)} required />
        </div>
        <table><thead><tr><th>Cuenta</th><th>Debe</th><th>Haber</th><th /></tr></thead><tbody>
          {lines.map((l, i) => <tr key={i}>
            <td><select value={l.account} onChange={(e) => setLine(i, { account: e.target.value })} required><option value="">—</option>{posting.map((a) => <option key={a.code} value={a.code}>{a.code} {a.name}</option>)}</select></td>
            <td><input inputMode="decimal" value={l.debit} onChange={(e) => setLine(i, { debit: e.target.value, credit: e.target.value ? '' : l.credit })} /></td>
            <td><input inputMode="decimal" value={l.credit} onChange={(e) => setLine(i, { credit: e.target.value, debit: e.target.value ? '' : l.debit })} /></td>
            <td>{lines.length > 2 && <button type="button" onClick={() => setLines(lines.filter((_, k) => k !== i))}>Quitar</button>}</td></tr>)}
        </tbody><tfoot><tr><td>Totales</td><td>{fmt(totalD / 100)}</td><td>{fmt(totalC / 100)}</td><td style={{ color: balanced ? '#0a7a2f' : '#b00020' }}>{invalid ? 'Importe inválido' : balanced ? 'Cuadra' : `Diferencia ${fmt(Math.abs(totalD - totalC) / 100)}`}</td></tr></tfoot></table>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" onClick={() => setLines([...lines, blank()])}>Agregar línea</button>
          <button disabled={!balanced}>Registrar asiento</button>
          <button type="button" onClick={() => setOpen(false)}>Cancelar</button>
        </div>
      </form>}

      <table><thead><tr><th>Número</th><th>Fecha</th><th>Glosa</th><th>Total</th><th>Origen</th><th /></tr></thead>
        <tbody>{list.data.map((e) => <tr key={e.id}><td>{e.number}{e.isReversed ? ' (revertido)' : ''}</td><td>{e.date}</td><td>{e.description}</td><td>{fmt(e.total)}</td><td>{e.sourceType}</td><td><button onClick={() => void show(e.id)}>Ver</button></td></tr>)}</tbody></table>

      {detail && <div style={{ border: '1px solid #888', padding: 12, marginTop: 12 }}>
        <h3>{detail.number} · {detail.date}</h3><p>{detail.description}</p>
        <table><thead><tr><th>Cuenta</th><th>Debe</th><th>Haber</th></tr></thead>
          <tbody>{detail.lines.map((l) => <tr key={l.lineNo}><td>{l.accountCode} {l.accountName}</td><td>{l.debit ? fmt(l.debit) : ''}</td><td>{l.credit ? fmt(l.credit) : ''}</td></tr>)}</tbody>
          <tfoot><tr><td>Total</td><td>{fmt(detail.totalDebit)}</td><td>{fmt(detail.totalCredit)}</td></tr></tfoot></table>
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          {can(AccPerms.EntriesPost) && !detail.isReversed && !detail.reversesId && <button onClick={() => void reverse(detail.id)}>Revertir con contra-asiento</button>}
          <button onClick={() => setDetail(null)}>Cerrar</button></div>
      </div>}
    </section>
  )
}
