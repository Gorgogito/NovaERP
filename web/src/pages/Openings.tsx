import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { todayPe } from '../dates'
import type { CashAccountDto, OpeningDto, PartnerSummary } from '../api/types'

const emptyDoc = { kind: 'receivable', partnerId: '', docType: '01', number: '', issueDate: '', dueDate: '', amount: '', accountCode: '121' }

/** Saldos al empezar a usar el sistema: deudas por documento y saldo de caja y bancos, contra la cuenta puente de apertura. */
export default function Openings({ accounts, onChange }: { accounts: CashAccountDto[]; onChange: () => Promise<unknown> }) {
  const { api } = useSession()
  const openings = useLoad<OpeningDto>('/api/treasury/openings')
  const customers = useLoad<PartnerSummary>('/api/masterdata/partners?role=customer&take=200')
  const suppliers = useLoad<PartnerSummary>('/api/masterdata/partners?role=supplier&take=200')
  const [date, setDate] = useState(() => todayPe())
  const [doc, setDoc] = useState(emptyDoc)
  const [bank, setBank] = useState({ accountId: '', amount: '' })
  const [err, setErr] = useState<string | null>(null)
  const [msg, setMsg] = useState<string | null>(null)
  const partners = doc.kind === 'receivable' ? customers.data : suppliers.data

  const run = async (path: string, body: unknown, done: string) => {
    setErr(null); setMsg(null)
    try { await api.request(path, { method: 'POST', body }); setMsg(done); await Promise.all([openings.load(), onChange()]); return true }
    catch (x) { setErr(x instanceof Error ? x.message : 'Error'); return false }
  }
  const saveDoc = async (e: FormEvent) => { e.preventDefault()
    if (await run('/api/treasury/openings/documents', { ...doc, date, amount: Number(doc.amount), counterAccountCode: null }, `Saldo de ${doc.number} registrado.`))
      setDoc({ ...doc, number: '', amount: '' })
  }
  const saveBank = async (e: FormEvent) => { e.preventDefault()
    if (await run(`/api/treasury/accounts/${bank.accountId}/opening`, { date, amount: Number(bank.amount), counterAccountCode: null }, 'Saldo de la cuenta registrado.'))
      setBank({ accountId: '', amount: '' })
  }
  const undo = (id: string) => run(`/api/treasury/openings/${id}/reverse`, { reason: 'Anulado desde la pantalla de saldos iniciales' }, 'Saldo inicial anulado.')
  const row = { display: 'flex', gap: 8, flexWrap: 'wrap', margin: '8px 0' } as const

  return (
    <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
      <strong>Saldos iniciales</strong>
      <p><small>Se registran contra la cuenta 591; no generan ventas, compras, IGV ni stock.</small></p>
      <Err msg={err ?? openings.err} />{msg && <p role="status">{msg}</p>}
      <label>Fecha de apertura <input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></label>
      <form onSubmit={(e) => void saveDoc(e)} style={row}>
        <select value={doc.kind} aria-label="Tipo de saldo" onChange={(e) => setDoc({ ...doc, kind: e.target.value, partnerId: '', accountCode: e.target.value === 'receivable' ? '121' : '4212' })}>
          <option value="receivable">Por cobrar</option><option value="payable">Por pagar</option></select>
        <select value={doc.partnerId} onChange={(e) => setDoc({ ...doc, partnerId: e.target.value })} required aria-label="Tercero"><option value="">Tercero…</option>{partners.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.legalName}</option>)}</select>
        <select value={doc.docType} onChange={(e) => setDoc({ ...doc, docType: e.target.value })} aria-label="Comprobante"><option value="01">Factura</option><option value="03">Boleta</option><option value="02">Recibo por honorarios</option><option value="00">Otro</option></select>
        <input placeholder="Serie-número" value={doc.number} onChange={(e) => setDoc({ ...doc, number: e.target.value.toUpperCase() })} maxLength={30} required />
        <label>Emisión <input type="date" value={doc.issueDate} max={date} onChange={(e) => setDoc({ ...doc, issueDate: e.target.value })} required /></label>
        <label>Vence <input type="date" value={doc.dueDate} min={doc.issueDate} onChange={(e) => setDoc({ ...doc, dueDate: e.target.value })} required /></label>
        <input placeholder="Saldo pendiente" inputMode="decimal" value={doc.amount} onChange={(e) => setDoc({ ...doc, amount: e.target.value })} required />
        <input value={doc.accountCode} onChange={(e) => setDoc({ ...doc, accountCode: e.target.value })} aria-label="Cuenta contable" style={{ width: 80 }} required />
        <button>Registrar documento</button>
      </form>
      <form onSubmit={(e) => void saveBank(e)} style={row}>
        <select value={bank.accountId} onChange={(e) => setBank({ ...bank, accountId: e.target.value })} required aria-label="Cuenta de caja o banco"><option value="">Caja o banco…</option>{accounts.filter((a) => a.isActive).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        <input placeholder="Saldo inicial" inputMode="decimal" value={bank.amount} onChange={(e) => setBank({ ...bank, amount: e.target.value })} required />
        <button>Registrar saldo de la cuenta</button>
      </form>
      {openings.data.length > 0 && <table><thead><tr><th>Fecha</th><th>Tipo</th><th>Importe</th><th>Asiento</th><th /></tr></thead>
        <tbody>{openings.data.map((o) => <tr key={o.id}><td>{o.date}</td><td>{o.accountId ? 'Caja o banco' : 'Documento'}</td><td>{fmt(o.amount)}</td><td>{o.journalNumber}</td>
          <td>{o.isReversed ? 'Anulado' : <button onClick={() => void undo(o.id)}>Anular</button>}</td></tr>)}</tbody></table>}
    </div>
  )
}
