import { useState, type FormEvent } from 'react'
import { useSession } from '../session'
import { fmt } from '../money'
import { Err } from './useLoad'
import { SalesPerms, EDOC_STATUS, DOC_NAME, CREDIT_REASONS, DEBIT_REASONS, TOTAL_REASONS, type InvoiceDto, type NoteDto } from '../api/types'

type Kind = 'credit' | 'debit'

/** Notas de un comprobante: lista y emisión. El servidor valida saldos, series y motivos. */
export default function Notes({ invoice, onIssued, onVoid, onRevert, onReissue }: { invoice: InvoiceDto; onIssued: () => Promise<unknown>; onVoid: (noteId: string) => void; onRevert: (noteId: string) => void; onReissue: (noteId: string) => void }) {
  const { can, api } = useSession()
  const [kind, setKind] = useState<Kind | null>(null)
  const [reason, setReason] = useState('01')
  const [why, setWhy] = useState('')
  const [series, setSeries] = useState('')
  const [values, setValues] = useState<Record<number, string>>({})
  const [concept, setConcept] = useState('')
  const [amount, setAmount] = useState('')
  const [last, setLast] = useState<NoteDto | null>(null)
  const [err, setErr] = useState<string | null>(null)

  const reasons = kind === 'debit' ? DEBIT_REASONS : CREDIT_REASONS
  const byQuantity = kind === 'credit' && reason === '07'
  const byAmount = kind === 'credit' && (reason === '05' || reason === '09')
  const total = kind === 'credit' && TOTAL_REASONS.includes(reason)

  const open = (k: Kind) => { setKind(k); setReason('01'); setWhy(''); setValues({}); setConcept(''); setAmount(''); setErr(null); setLast(null)
    setSeries(`${invoice.docTypeCode === '03' ? 'B' : 'F'}${k === 'credit' ? 'C' : 'D'}01`) }

  const submit = async (e: FormEvent) => {
    e.preventDefault(); setErr(null)
    const lines = kind === 'debit'
      ? [{ description: concept, amount: Number(amount), affectation: reason === '03' ? 'unaffected' : 'taxed' }]
      : total ? null
      : Object.entries(values).filter(([, v]) => v.trim() !== '').map(([n, v]) => ({ invoiceLineNo: Number(n), [byQuantity ? 'quantity' : 'amount']: Number(v) }))
    try {
      const note = await api.request<NoteDto>(`/api/sales/invoices/${invoice.id}/${kind}-notes`, { method: 'POST', body: { seriesCode: series, reasonCode: reason, reason: why, issueDate: null, lines } })
      setKind(null); setLast(note); await onIssued()
    } catch (x) { setErr(x instanceof Error ? x.message : 'Error') }
  }

  return (
    <div style={{ margin: '8px 0' }}>
      {!!invoice.notes?.length && <table><thead><tr><th>Nota</th><th>Número</th><th>Fecha</th><th>Total</th><th /></tr></thead>
        <tbody>{invoice.notes.map((n) => <tr key={n.id}><td>{DOC_NAME[n.docTypeCode]}</td><td>{n.number}</td><td>{n.issueDate}</td><td>{fmt(n.total)}</td>
          <td>{n.isVoided ? (n.replacedByNumber ? `Rechazada, reemplazada por ${n.replacedByNumber}` : n.electronicStatus === 'rejected' ? 'Rechazada y revertida' : 'Anulada')
            : <>{n.electronicStatus === 'rejected' && 'Rechazada '}{can(SalesPerms.Void) && (n.electronicStatus === 'rejected'
              ? <>{can(SalesPerms.Invoice) && <button type="button" onClick={() => onReissue(n.id)}>Reemitir</button>}<button type="button" onClick={() => onRevert(n.id)}>Revertir</button></>
              : <button type="button" onClick={() => onVoid(n.id)}>Anular</button>)}</>}</td></tr>)}</tbody></table>}
      {last && <p role="status">{DOC_NAME[last.docTypeCode]} {last.number} emitida: {EDOC_STATUS[last.electronic?.status ?? ''] ?? '—'}</p>}
      {can(SalesPerms.Invoice) && !kind && invoice.electronic?.status === 'accepted' && !invoice.electronic.voidedAt && !invoice.electronic.voidPending && <div style={{ display: 'flex', gap: 8 }}>
        <button onClick={() => open('credit')}>Nota de crédito</button><button onClick={() => open('debit')}>Nota de débito</button></div>}
      {kind && <form onSubmit={(e) => void submit(e)} style={{ border: '1px solid #ccc', padding: 12, display: 'grid', gap: 8 }}>
        <strong>{kind === 'credit' ? 'Nueva nota de crédito' : 'Nueva nota de débito'}</strong>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <input value={series} onChange={(e) => setSeries(e.target.value.toUpperCase())} style={{ width: 70 }} aria-label="Serie" required />
          <select value={reason} onChange={(e) => { setReason(e.target.value); setValues({}) }} aria-label="Motivo">{Object.entries(reasons).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
          <input placeholder="Sustento" value={why} onChange={(e) => setWhy(e.target.value)} maxLength={250} required style={{ flex: 1 }} />
        </div>
        {total && <small>Se anula el comprobante completo y la mercadería vuelve al inventario.</small>}
        {(byQuantity || byAmount) && <table><thead><tr><th>Línea</th><th>Facturado</th><th>{byQuantity ? 'Cantidad a devolver' : 'Importe a rebajar (sin IGV)'}</th></tr></thead>
          <tbody>{invoice.lines.map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.description}</td><td>{byQuantity ? l.quantity : fmt(l.netAmount)}</td>
            <td><input inputMode="decimal" value={values[l.lineNo] ?? ''} onChange={(e) => setValues({ ...values, [l.lineNo]: e.target.value })} aria-label={`Línea ${l.lineNo}`} /></td></tr>)}</tbody></table>}
        {kind === 'debit' && <div style={{ display: 'flex', gap: 8 }}>
          <input placeholder="Concepto" value={concept} onChange={(e) => setConcept(e.target.value)} maxLength={250} required style={{ flex: 1 }} />
          <input placeholder="Importe sin IGV" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} required />
          {reason === '03' && <small>Las penalidades van sin IGV.</small>}</div>}
        <Err msg={err} />
        <div style={{ display: 'flex', gap: 8 }}><button>Emitir</button><button type="button" onClick={() => setKind(null)}>Cancelar</button></div>
      </form>}
    </div>
  )
}
