import { useState, type FormEvent } from 'react'
import { useLoad, Err } from './useLoad'
import { useSession } from '../session'
import { fmt } from '../money'
import { todayPe } from '../dates'
import { PurPerms, type PurchaseInvoiceDto, type SupplierNoteDto } from '../api/types'

const REASONS: Record<string, string> = { return: 'Devolución', discount: 'Rebaja (nota de crédito)', price_increase: 'Aumento de precio (nota de débito)' }

/** Notas de crédito y débito del proveedor sobre una factura registrada. */
export default function SupplierNotes({ invoiceId, onChange, onClose }: { invoiceId: string; onChange: () => Promise<unknown>; onClose: () => void }) {
  const { api, can } = useSession()
  const notes = useLoad<SupplierNoteDto>(`/api/purchasing/invoices/${invoiceId}/notes`)
  const [invoice, setInvoice] = useState<PurchaseInvoiceDto | null>(null)
  const [reason, setReason] = useState('return')
  const [head, setHead] = useState({ series: '', number: '', issueDate: todayPe() })
  const [values, setValues] = useState<Record<number, string>>({})
  const [err, setErr] = useState<string | null>(null)

  const run = async (fn: () => Promise<unknown>) => { setErr(null); try { await fn(); await Promise.all([notes.load(), onChange()]) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const start = async () => { setErr(null); try { setInvoice(await api.request<PurchaseInvoiceDto>(`/api/purchasing/invoices/${invoiceId}`)) } catch (x) { setErr(x instanceof Error ? x.message : 'Error') } }
  const submit = (e: FormEvent) => { e.preventDefault(); void run(async () => {
    const lines = Object.entries(values).filter(([, v]) => v.trim() !== '').map(([n, v]) => ({ lineNo: Number(n), [reason === 'return' ? 'quantity' : 'amount']: Number(v) }))
    await api.request(`/api/purchasing/invoices/${invoiceId}/notes`, { method: 'POST', body: { reason, ...head, postingDate: null, description: null, igv: null, lines } })
    setInvoice(null); setValues({})
  }) }

  return (
    <div style={{ border: '1px solid #ccc', padding: 12, margin: '8px 0' }}>
      <strong>Notas del proveedor</strong>
      <Err msg={err ?? notes.err} />
      {notes.data.length > 0 && <table><thead><tr><th>Número</th><th>Motivo</th><th>Emisión</th><th>Total</th><th /></tr></thead>
        <tbody>{notes.data.map((n) => <tr key={n.id}><td>{n.number}</td><td>{REASONS[n.reason]}</td><td>{n.issueDate}</td><td>{fmt(n.total)}</td>
          <td>{n.isReversed ? 'Anulada' : can(PurPerms.Reverse) && <button onClick={() => void run(() => api.request(`/api/purchasing/notes/${n.id}/reverse`, { method: 'POST', body: { reason: 'Anulada desde compras' } }))}>Anular</button>}</td></tr>)}</tbody></table>}
      {invoice && <form onSubmit={submit} style={{ display: 'grid', gap: 8, margin: '8px 0' }}>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <select value={reason} onChange={(e) => { setReason(e.target.value); setValues({}) }} aria-label="Motivo">{Object.entries(REASONS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
          <input placeholder="Serie" value={head.series} onChange={(e) => setHead({ ...head, series: e.target.value.toUpperCase() })} maxLength={4} required style={{ width: 70 }} />
          <input placeholder="Número" value={head.number} onChange={(e) => setHead({ ...head, number: e.target.value })} maxLength={8} required />
          <label>Emisión <input type="date" value={head.issueDate} onChange={(e) => setHead({ ...head, issueDate: e.target.value })} required /></label>
        </div>
        <table><thead><tr><th>Línea</th><th>Facturado</th><th>{reason === 'return' ? 'Cantidad devuelta' : 'Importe sin IGV'}</th></tr></thead>
          <tbody>{invoice.lines.map((l) => <tr key={l.lineNo}><td>{l.itemCode} · {l.description}</td><td>{reason === 'return' ? l.quantity : fmt(l.netAmount)}</td>
            <td><input inputMode="decimal" value={values[l.lineNo] ?? ''} onChange={(e) => setValues({ ...values, [l.lineNo]: e.target.value })} aria-label={`Línea ${l.lineNo}`} /></td></tr>)}</tbody></table>
        <div style={{ display: 'flex', gap: 8 }}><button>Registrar nota</button><button type="button" onClick={() => setInvoice(null)}>Cancelar</button></div>
      </form>}
      <div style={{ display: 'flex', gap: 8 }}>
        {can(PurPerms.Bill) && !invoice && <button onClick={() => void start()}>Nueva nota</button>}
        <button onClick={onClose}>Cerrar notas</button>
      </div>
    </div>
  )
}
